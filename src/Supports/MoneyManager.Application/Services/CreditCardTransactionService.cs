using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.DTOs.Response;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Interfaces;
using MoneyManager.Observability;

namespace MoneyManager.Application.Services;

public interface ICreditCardTransactionService
{
    Task<IEnumerable<CreditCardTransactionResponseDto>> CreateAsync(string userId, CreateCreditCardTransactionRequestDto request);
    Task<IEnumerable<CreditCardTransactionResponseDto>> GetAllAsync(string userId);
    Task<IEnumerable<CreditCardTransactionResponseDto>> GetByCardAsync(string userId, string creditCardId);

    /// <summary>
    /// Uma parcela da compra pelo id. Inexistente, excluída ou de outro usuário:
    /// <see cref="KeyNotFoundException"/>.
    /// </summary>
    Task<CreditCardTransactionResponseDto> GetByIdAsync(string userId, string id);
    Task<IEnumerable<CreditCardTransactionResponseDto>> UpdateAsync(string userId, string id, UpdateCreditCardTransactionRequestDto request);

    /// <summary>
    /// Muda só a categoria da compra, em todas as parcelas, inclusive as de faturas fechadas, pagas ou
    /// vencidas. Valor, parcelas, datas, descrição e total das faturas não são tocados. Usado pela
    /// confirmação de recategorização do assistente (especificação 010); a edição pela tela continua em
    /// <see cref="UpdateAsync"/>, que bloqueia faturas fechadas. Compra inexistente, excluída ou de
    /// outro usuário: <see cref="KeyNotFoundException"/>.
    /// </summary>
    Task UpdateCategoryAsync(string userId, string id, string categoryId);

    Task DeleteAsync(string userId, string id);
}

public class CreditCardTransactionService : ICreditCardTransactionService
{
    /// <summary>Origem das transações criadas pela confirmação de importação de fatura.</summary>
    public const string InvoiceImportSource = "invoice_import";

    private readonly IUnitOfWork _unitOfWork;
    private readonly ICreditCardInvoiceService _invoiceService;
    private readonly IProcessLogger _processLogger;

    public CreditCardTransactionService(
        IUnitOfWork unitOfWork,
        ICreditCardInvoiceService invoiceService,
        IProcessLogger processLogger)
    {
        _unitOfWork = unitOfWork;
        _invoiceService = invoiceService;
        _processLogger = processLogger;
    }

    public async Task<IEnumerable<CreditCardTransactionResponseDto>> CreateAsync(string userId, CreateCreditCardTransactionRequestDto request)
    {
        _processLogger.AddStep("Creating credit card transaction", new Dictionary<string, object?>
        {
            ["creditCardId"] = request.CreditCardId,
            ["totalAmount"] = request.TotalAmount,
            ["installments"] = request.TotalInstallments
        });

        if (!string.IsNullOrEmpty(request.ClientRequestId))
        {
            var allForUser = await _unitOfWork.CreditCardTransactions.GetByUserAsync(userId);
            var duplicateParent = allForUser.FirstOrDefault(t =>
                t.ParentTransactionId == null &&
                t.Description == request.Description &&
                t.TotalAmount == request.TotalAmount &&
                t.PurchaseDate.Date == request.PurchaseDate.Date &&
                t.CreditCardId == request.CreditCardId);
            if (duplicateParent != null)
            {
                _processLogger.AddWarning("Possible duplicate credit card transaction detected", new Dictionary<string, object?>
                {
                    ["clientRequestId"] = request.ClientRequestId
                });
            }
        }

        var card = await _unitOfWork.CreditCards.GetByIdAsync(request.CreditCardId);
        if (card == null || card.UserId != userId || card.IsDeleted)
            throw new KeyNotFoundException("Credit card not found");

        await _invoiceService.EnsureCurrentOpenInvoiceAsync(userId, card);

        var totalInstallments = request.IsRefund ? 1 : Math.Max(1, request.TotalInstallments);

        // Importação de fatura: fatura de destino explícita e parcelamento podendo começar em X
        var isInvoiceImport = request.Source == InvoiceImportSource;
        var targetReferenceMonth = isInvoiceImport ? request.TargetReferenceMonth : null;
        var firstInstallment = isInvoiceImport
            ? Math.Clamp(request.FirstInstallmentNumber ?? 1, 1, totalInstallments)
            : 1;
        var installmentAmount = Math.Round(request.TotalAmount / totalInstallments, 2, MidpointRounding.AwayFromZero);

        var roundingDiff = request.TotalAmount - (installmentAmount * totalInstallments);

        string? parentId = null;
        var created = new List<CreditCardTransaction>();
        var invoiceIdsTouched = new HashSet<string>();

        for (var i = firstInstallment; i <= totalInstallments; i++)
        {
            string referenceMonth;
            CreditCardInvoice invoice;

            if (targetReferenceMonth is not null)
            {
                referenceMonth = CreditCardDateUtils.AddMonths(targetReferenceMonth, i - firstInstallment);
                invoice = await _invoiceService.GetOrCreateInvoiceAsync(
                    userId, card, referenceMonth, ResolveInitialStatusForImportedInstallment(referenceMonth, card));
            }
            else
            {
                var monthOffset = request.FirstInstallmentOnCurrentInvoice ? i - 1 : i;
                var targetDate = CreditCardDateUtils.SafeInstallmentDate(request.PurchaseDate, monthOffset);
                referenceMonth = CreditCardDateUtils.ReferenceMonthForPurchaseDate(targetDate, card.ClosingDay);

                var initialStatus = ResolveInitialStatusForInstallment(referenceMonth);
                invoice = await _invoiceService.GetOrCreateInvoiceAsync(userId, card, referenceMonth, initialStatus);

                // Compra realizada exatamente no dia de fechamento após o worker ter fechado a fatura:
                // o worker já abriu a fatura do período seguinte — redirecionar a parcela para ela.
                // Inclui "Paid" pois a fatura pode já ter sido fechada e paga no mesmo dia do fechamento.
                if ((invoice.Status == InvoiceStatus.Closed || invoice.Status == InvoiceStatus.Overdue || invoice.Status == InvoiceStatus.Paid)
                    && targetDate.Date == invoice.ClosingDate.Date)
                {
                    referenceMonth = CreditCardDateUtils.AddMonths(referenceMonth, 1);
                    var nextStatus = ResolveInitialStatusForInstallment(referenceMonth);
                    invoice = await _invoiceService.GetOrCreateInvoiceAsync(userId, card, referenceMonth, nextStatus);
                }
            }

            // Sync bancário e importação de fatura registram o que o banco já faturou, inclusive em faturas fechadas
            if (request.Source != "bank_sync" && !isInvoiceImport
                && (invoice.Status == InvoiceStatus.Closed
                    || invoice.Status == InvoiceStatus.Paid
                    || invoice.Status == InvoiceStatus.Overdue))
            {
                throw new InvalidOperationException($"Invoice for {referenceMonth} is not accepting new transactions");
            }

            var amountForInstallment = installmentAmount;
            if (i == totalInstallments && roundingDiff != 0)
            {
                amountForInstallment += roundingDiff;
            }

            // Estorno: o valor é negativo para liberar o limite da fatura
            if (request.IsRefund)
            {
                amountForInstallment = -Math.Abs(amountForInstallment);
            }

            var transaction = new CreditCardTransaction
            {
                UserId = userId,
                CreditCardId = card.Id,
                InvoiceId = invoice.Id,
                Description = request.Description,
                CategoryId = request.CategoryId,
                PurchaseDate = request.PurchaseDate,
                TotalAmount = request.TotalAmount,
                InstallmentAmount = amountForInstallment,
                InstallmentNumber = i,
                TotalInstallments = totalInstallments,
                ParentTransactionId = parentId,
                Type = request.IsRefund
                    ? MoneyManager.Domain.Enums.CreditCardTransactionType.Refund
                    : MoneyManager.Domain.Enums.CreditCardTransactionType.Purchase,
                Source = request.Source,
                ExternalId = request.ExternalId,
                IsPending = request.IsPending,
                OpenBankingCategoryId = request.OpenBankingCategoryId,
                InvoiceImportId = isInvoiceImport ? request.InvoiceImportId : null,
                ImportFingerprint = isInvoiceImport && i == firstInstallment ? request.ImportFingerprint : null
            };

            await _unitOfWork.CreditCardTransactions.AddAsync(transaction);
            await _unitOfWork.SaveChangesAsync();

            if (i == firstInstallment)
            {
                parentId = transaction.Id;
            }

            invoiceIdsTouched.Add(invoice.Id);
            created.Add(transaction);
        }

        foreach (var invoiceId in invoiceIdsTouched)
        {
            await _invoiceService.RecalculateTotalAsync(userId, invoiceId);
        }

        _processLogger.AddStep("Credit card transaction created", new Dictionary<string, object?>
        {
            ["parentId"] = parentId,
            ["installmentsCreated"] = created.Count
        });

        var categories = (await _unitOfWork.Categories.GetAllAsync())
            .Where(c => c.UserId == userId && !c.IsDeleted)
            .ToDictionary(c => c.Id);

        return created.Select(t =>
        {
            Category? category = null;
            if (!string.IsNullOrWhiteSpace(t.CategoryId))
            {
                categories.TryGetValue(t.CategoryId, out category);
            }
            return MapToDto(t, card, category);
        });
    }

    public async Task<IEnumerable<CreditCardTransactionResponseDto>> GetAllAsync(string userId)
    {
        var transactions = (await _unitOfWork.CreditCardTransactions.GetByUserAsync(userId)).ToList();
        return await BuildDtosAsync(userId, transactions);
    }

    public async Task<IEnumerable<CreditCardTransactionResponseDto>> GetByCardAsync(string userId, string creditCardId)
    {
        var card = await _unitOfWork.CreditCards.GetByIdAsync(creditCardId);
        if (card == null || card.UserId != userId || card.IsDeleted)
            throw new KeyNotFoundException("Credit card not found");

        var transactions = (await _unitOfWork.CreditCardTransactions.GetByCardAsync(userId, creditCardId)).ToList();
        return await BuildDtosAsync(userId, transactions);
    }

    public async Task<CreditCardTransactionResponseDto> GetByIdAsync(string userId, string id)
    {
        var transaction = await _unitOfWork.CreditCardTransactions.GetByIdAsync(id);
        if (transaction == null || transaction.UserId != userId || transaction.IsDeleted)
            throw new KeyNotFoundException("Transaction not found");

        return (await BuildDtosAsync(userId, [transaction])).Single();
    }

    public async Task UpdateCategoryAsync(string userId, string id, string categoryId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(categoryId);
        _processLogger.AddStep("Updating credit card purchase category", new Dictionary<string, object?>
        {
            ["transactionId"] = id
        });

        var transaction = await _unitOfWork.CreditCardTransactions.GetByIdAsync(id);
        if (transaction == null || transaction.UserId != userId || transaction.IsDeleted)
            throw new KeyNotFoundException("Transaction not found");

        // Todas as parcelas da compra, como na edição; nenhuma conferência de fatura, porque só a categoria muda
        var parentId = transaction.ParentTransactionId ?? transaction.Id;
        var installments = new List<CreditCardTransaction> { transaction };
        if (transaction.ParentTransactionId != null)
        {
            var parent = await _unitOfWork.CreditCardTransactions.GetByIdAsync(parentId);
            if (parent != null && !parent.IsDeleted && parent.UserId == userId)
                installments.Add(parent);
        }

        var siblings = await _unitOfWork.CreditCardTransactions.GetByParentAsync(userId, parentId) ?? [];
        installments.AddRange(siblings.Where(sibling => !sibling.IsDeleted && sibling.UserId == userId));

        foreach (var installment in installments.DistinctBy(item => item.Id))
        {
            installment.CategoryId = categoryId;
            installment.UpdatedAt = DateTime.UtcNow;
            await _unitOfWork.CreditCardTransactions.UpdateAsync(installment);
        }

        await _unitOfWork.SaveChangesAsync();

        _processLogger.AddStep("Credit card purchase category updated", new Dictionary<string, object?>
        {
            ["transactionId"] = id,
            ["installmentsUpdated"] = installments.DistinctBy(item => item.Id).Count()
        });
    }

    public async Task<IEnumerable<CreditCardTransactionResponseDto>> UpdateAsync(string userId, string id, UpdateCreditCardTransactionRequestDto request)
    {
        _processLogger.AddStep("Updating credit card transaction", new Dictionary<string, object?>
        {
            ["transactionId"] = id,
            ["totalAmount"] = request.TotalAmount
        });

        var transaction = await _unitOfWork.CreditCardTransactions.GetByIdAsync(id);
        if (transaction == null || transaction.UserId != userId || transaction.IsDeleted)
            throw new KeyNotFoundException("Transaction not found");

        var invoice = await _unitOfWork.CreditCardInvoices.GetByIdAsync(transaction.InvoiceId);
        if (invoice == null || invoice.IsDeleted)
            throw new KeyNotFoundException("Invoice not found");

        // Coletar todas as parcelas da mesma compra
        var parentId = transaction.ParentTransactionId ?? transaction.Id;
        var siblings = (await _unitOfWork.CreditCardTransactions.GetByParentAsync(userId, parentId)).ToList();

        var allInstallments = new List<CreditCardTransaction> { transaction };
        if (transaction.ParentTransactionId == null)
        {
            allInstallments.AddRange(siblings.Where(s => s.Id != transaction.Id));
        }
        else
        {
            var parent = await _unitOfWork.CreditCardTransactions.GetByIdAsync(parentId);
            if (parent != null && !parent.IsDeleted)
                allInstallments.Add(parent);
            allInstallments.AddRange(siblings.Where(s => s.Id != transaction.Id));
        }

        allInstallments = allInstallments.DistinctBy(t => t.Id).OrderBy(t => t.InstallmentNumber).ToList();

        // Validar que todas as faturas permitem edição
        foreach (var installment in allInstallments)
        {
            var inv = await _unitOfWork.CreditCardInvoices.GetByIdAsync(installment.InvoiceId);
            if (inv == null || inv.IsDeleted)
                throw new KeyNotFoundException("Invoice not found");
            if (inv.Status != InvoiceStatus.Open && inv.Status != InvoiceStatus.Pending)
                throw new InvalidOperationException("Não é possível editar transações vinculadas a faturas fechadas, pagas ou vencidas");
        }

        var totalInstallments = allInstallments.Count;
        var amountChanged = request.TotalAmount != transaction.TotalAmount;
        decimal installmentAmount = 0;
        decimal roundingDiff = 0;

        if (amountChanged)
        {
            installmentAmount = Math.Round(request.TotalAmount / totalInstallments, 2, MidpointRounding.AwayFromZero);
            roundingDiff = request.TotalAmount - (installmentAmount * totalInstallments);
        }

        var invoiceIdsTouched = new HashSet<string>();

        for (var i = 0; i < allInstallments.Count; i++)
        {
            var inst = allInstallments[i];
            inst.Description = request.Description;
            inst.CategoryId = request.CategoryId;
            inst.PurchaseDate = request.PurchaseDate;

            if (amountChanged)
            {
                inst.TotalAmount = request.TotalAmount;
                inst.InstallmentAmount = (i == allInstallments.Count - 1 && roundingDiff != 0)
                    ? installmentAmount + roundingDiff
                    : installmentAmount;
            }

            inst.UpdatedAt = DateTime.UtcNow;
            await _unitOfWork.CreditCardTransactions.UpdateAsync(inst);
            invoiceIdsTouched.Add(inst.InvoiceId);
        }

        await _unitOfWork.SaveChangesAsync();

        foreach (var invoiceId in invoiceIdsTouched)
        {
            await _invoiceService.RecalculateTotalAsync(userId, invoiceId);
        }

        _processLogger.AddStep("Credit card transaction updated", new Dictionary<string, object?>
        {
            ["transactionId"] = id,
            ["installmentsUpdated"] = allInstallments.Count
        });

        return await BuildDtosAsync(userId, allInstallments);
    }

    public async Task DeleteAsync(string userId, string id)
    {
        _processLogger.AddStep("Deleting credit card transaction", new Dictionary<string, object?> { ["transactionId"] = id });

        var transaction = await _unitOfWork.CreditCardTransactions.GetByIdAsync(id);
        if (transaction == null || transaction.UserId != userId || transaction.IsDeleted)
            throw new KeyNotFoundException("Transaction not found");

        var invoice = await _unitOfWork.CreditCardInvoices.GetByIdAsync(transaction.InvoiceId);
        if (invoice == null || invoice.IsDeleted)
            throw new KeyNotFoundException("Invoice not found");

        var parentId = transaction.ParentTransactionId ?? transaction.Id;
        var siblings = (await _unitOfWork.CreditCardTransactions.GetByParentAsync(userId, parentId)).ToList();
        var allInstallments = new List<CreditCardTransaction> { transaction };

        if (transaction.ParentTransactionId == null)
        {
            allInstallments.AddRange(siblings.Where(s => s.Id != transaction.Id));
        }
        else
        {
            var parent = await _unitOfWork.CreditCardTransactions.GetByIdAsync(parentId);
            if (parent != null && !parent.IsDeleted)
            {
                allInstallments.Add(parent);
            }
            allInstallments.AddRange(siblings.Where(s => s.Id != transaction.Id));
        }

        var invoiceIdsTouched = new HashSet<string>();
        foreach (var installment in allInstallments.DistinctBy(t => t.Id))
        {
            var inv = installment.Id == transaction.Id
                ? invoice
                : await _unitOfWork.CreditCardInvoices.GetByIdAsync(installment.InvoiceId);

            if (inv == null || inv.IsDeleted)
                continue;

            if (inv.Status != InvoiceStatus.Open && inv.Status != InvoiceStatus.Pending)
                throw new InvalidOperationException("Cannot delete transactions linked to closed, paid or overdue invoices");

            installment.IsDeleted = true;
            installment.UpdatedAt = DateTime.UtcNow;
            await _unitOfWork.CreditCardTransactions.UpdateAsync(installment);
            invoiceIdsTouched.Add(inv.Id);
        }

        await _unitOfWork.SaveChangesAsync();

        foreach (var invoiceId in invoiceIdsTouched)
        {
            await _invoiceService.RecalculateTotalAsync(userId, invoiceId);
        }

        _processLogger.AddStep("Credit card transaction deleted", new Dictionary<string, object?> { ["transactionId"] = id });
    }

    private static InvoiceStatus ResolveInitialStatusForInstallment(string referenceMonth)
    {
        var (refYear, refMonth) = CreditCardDateUtils.ParseReferenceMonth(referenceMonth);
        var today = DateTime.UtcNow.Date;
        var firstDay = new DateTime(refYear, refMonth, 1);

        if (firstDay.Year < today.Year ||
            (firstDay.Year == today.Year && firstDay.Month <= today.Month))
        {
            return InvoiceStatus.Open;
        }

        return InvoiceStatus.Pending;
    }

    // Fatura criada pela importação: mês já fechado nasce Closed; os demais seguem a regra normal
    private static InvoiceStatus ResolveInitialStatusForImportedInstallment(string referenceMonth, CreditCard card)
    {
        var closingDate = CreditCardDateUtils.ComputeClosingDate(referenceMonth, card.ClosingDay);
        return closingDate.Date < DateTime.UtcNow.Date
            ? InvoiceStatus.Closed
            : ResolveInitialStatusForInstallment(referenceMonth);
    }

    private async Task<List<CreditCardTransactionResponseDto>> BuildDtosAsync(string userId, List<CreditCardTransaction> transactions)
    {
        if (transactions.Count == 0)
            return [];

        var cardIds = transactions.Select(t => t.CreditCardId).Distinct().ToHashSet();
        var cards = (await _unitOfWork.CreditCards.GetByUserAsync(userId))
            .Where(c => cardIds.Contains(c.Id))
            .ToDictionary(c => c.Id);

        var categoryIds = transactions
            .Where(t => !string.IsNullOrWhiteSpace(t.CategoryId))
            .Select(t => t.CategoryId!)
            .Distinct()
            .ToHashSet();

        var categories = (await _unitOfWork.Categories.GetAllAsync())
            .Where(c => c.UserId == userId && !c.IsDeleted && categoryIds.Contains(c.Id))
            .ToDictionary(c => c.Id);

        return transactions.Select(t =>
        {
            cards.TryGetValue(t.CreditCardId, out var card);
            Category? category = null;
            if (!string.IsNullOrWhiteSpace(t.CategoryId))
            {
                categories.TryGetValue(t.CategoryId, out category);
            }
            return MapToDto(t, card, category);
        }).ToList();
    }

    private static CreditCardTransactionResponseDto MapToDto(CreditCardTransaction transaction, CreditCard? card, Category? category)
    {
        return new CreditCardTransactionResponseDto
        {
            Id = transaction.Id,
            CreditCardId = transaction.CreditCardId,
            InvoiceId = transaction.InvoiceId,
            Description = transaction.Description,
            CategoryId = transaction.CategoryId,
            CategoryName = category?.Name ?? string.Empty,
            CategoryColor = category?.Color ?? "#64748b",
            PurchaseDate = transaction.PurchaseDate,
            TotalAmount = transaction.TotalAmount,
            InstallmentAmount = transaction.InstallmentAmount,
            InstallmentNumber = transaction.InstallmentNumber,
            TotalInstallments = transaction.TotalInstallments,
            ParentTransactionId = transaction.ParentTransactionId,
            Currency = card?.Currency ?? "BRL",
            Type = transaction.Type.ToString(),
            CreatedAt = transaction.CreatedAt,
            UpdatedAt = transaction.UpdatedAt
        };
    }
}
