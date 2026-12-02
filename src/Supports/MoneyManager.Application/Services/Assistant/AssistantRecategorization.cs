using MongoDB.Bson;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Interfaces;

namespace MoneyManager.Application.Services.Assistant;

/// <summary>Transação de conta ou compra de cartão que uma recategorização vai alterar.</summary>
internal sealed record AssistantRecategorizationTarget(
    AssistantTransactionSource Source,
    string TransactionId,
    string? CategoryId,
    string Description,
    DateTime Date,
    decimal Amount,
    string Currency,
    int Installments,
    Transaction? AccountTransaction,
    CreditCardTransaction? CardTransaction);

/// <summary>
/// Regras comuns à proposta (<c>propor_recategorizacao</c>) e à confirmação de uma
/// recategorização. Seguem a edição manual da tela: transação de conta aceita categoria do mesmo
/// tipo (receita ou despesa) e transferência não tem categoria; compra de cartão aceita categoria de
/// despesa e, se for parcelada, muda em todas as parcelas, desde que nenhuma esteja em fatura
/// fechada, paga ou vencida.
/// </summary>
internal static class AssistantRecategorization
{
    public const string UncategorizedName = AssistantLedger.UncategorizedName;

    public const string TransactionNotFoundMessage = "A transação não foi encontrada.";
    public const string CategoryNotFoundMessage = "A categoria não foi encontrada.";
    public const string TransferMessage = "Transferências entre contas não têm categoria.";
    public const string AccountNotFoundMessage = "A conta da transação não existe mais.";
    public const string ClosedInvoiceMessage =
        "A compra tem parcelas em faturas fechadas, pagas ou vencidas, por isso a categoria não pode ser alterada.";

    /// <summary>
    /// Transação de conta ou compra de cartão não excluída do usuário. Id malformado, inexistente,
    /// excluído ou de outro usuário: nulo.
    /// </summary>
    public static async Task<AssistantRecategorizationTarget?> LoadTargetAsync(IUnitOfWork unitOfWork, string userId, string transactionId)
    {
        if (!ObjectId.TryParse(transactionId, out _))
            return null;

        var transaction = await unitOfWork.Transactions.GetByIdAsync(transactionId);
        if (transaction is not null)
        {
            return transaction.UserId == userId && !transaction.IsDeleted
                ? new AssistantRecategorizationTarget(
                    AssistantTransactionSource.Account,
                    transaction.Id,
                    transaction.CategoryId,
                    transaction.Description,
                    transaction.Date,
                    transaction.Amount,
                    string.IsNullOrWhiteSpace(transaction.Currency) ? "BRL" : transaction.Currency,
                    1,
                    transaction,
                    null)
                : null;
        }

        var item = await unitOfWork.CreditCardTransactions.GetByIdAsync(transactionId);
        if (item is null || item.UserId != userId || item.IsDeleted)
            return null;

        var card = string.IsNullOrEmpty(item.CreditCardId) ? null : await unitOfWork.CreditCards.GetByIdAsync(item.CreditCardId);
        return new AssistantRecategorizationTarget(
            AssistantTransactionSource.Card,
            item.Id,
            item.CategoryId,
            item.Description,
            item.PurchaseDate,
            Math.Abs(item.TotalAmount),
            card is not null && card.UserId == userId && !string.IsNullOrWhiteSpace(card.Currency) ? card.Currency : "BRL",
            Math.Max(1, item.TotalInstallments),
            null,
            item);
    }

    /// <summary>Categoria ativa do usuário; inexistente, excluída ou de outro usuário: nula.</summary>
    public static async Task<Category?> LoadCategoryAsync(IUnitOfWork unitOfWork, string userId, string categoryId)
    {
        if (!ObjectId.TryParse(categoryId, out _))
            return null;

        var category = await unitOfWork.Categories.GetByIdAsync(categoryId);
        return category is not null && category.UserId == userId && !category.IsDeleted ? category : null;
    }

    /// <summary>Nome da categoria atual; "Sem categoria" quando não há uma categoria ativa do usuário.</summary>
    public static async Task<string> ResolveCategoryNameAsync(IUnitOfWork unitOfWork, string userId, string? categoryId)
    {
        if (string.IsNullOrEmpty(categoryId))
            return UncategorizedName;

        var category = await LoadCategoryAsync(unitOfWork, userId, categoryId);
        return category?.Name ?? UncategorizedName;
    }

    /// <summary>Motivo de a categoria não servir para a transação; nulo quando serve.</summary>
    public static string? CheckCategory(AssistantRecategorizationTarget target, Category category)
    {
        if (target.Source == AssistantTransactionSource.Card)
        {
            return category.Type == CategoryType.Expense
                ? null
                : $"Compras de cartão só aceitam categorias de despesa, e \"{category.Name}\" é de receita.";
        }

        var transaction = target.AccountTransaction!;
        if (transaction.Type == TransactionType.Transfer)
            return TransferMessage;

        var expected = transaction.Type == TransactionType.Income ? CategoryType.Income : CategoryType.Expense;
        return category.Type == expected
            ? null
            : expected == CategoryType.Income
                ? $"A transação é uma receita e \"{category.Name}\" é uma categoria de despesa."
                : $"A transação é uma despesa e \"{category.Name}\" é uma categoria de receita.";
    }

    /// <summary>
    /// Motivo de a transação não poder ser editada agora, pela mesma regra da edição manual; nulo
    /// quando pode: a conta da transação existe e nenhuma parcela da compra está em fatura fechada,
    /// paga ou vencida.
    /// </summary>
    public static async Task<string?> CheckEditableAsync(IUnitOfWork unitOfWork, string userId, AssistantRecategorizationTarget target)
    {
        if (target.Source == AssistantTransactionSource.Account)
        {
            var transaction = target.AccountTransaction!;
            if (transaction.Type == TransactionType.Transfer)
                return TransferMessage;

            var account = await unitOfWork.Accounts.GetByIdAsync(transaction.AccountId);
            return account is null || account.UserId != userId || account.IsDeleted ? AccountNotFoundMessage : null;
        }

        foreach (var installment in await LoadInstallmentsAsync(unitOfWork, userId, target.CardTransaction!))
        {
            var invoice = string.IsNullOrEmpty(installment.InvoiceId)
                ? null
                : await unitOfWork.CreditCardInvoices.GetByIdAsync(installment.InvoiceId);
            if (invoice is null || invoice.IsDeleted || invoice.Status is not (InvoiceStatus.Open or InvoiceStatus.Pending))
                return ClosedInvoiceMessage;
        }

        return null;
    }

    /// <summary>Todas as parcelas da compra, reunidas como na edição manual de compra de cartão.</summary>
    private static async Task<List<CreditCardTransaction>> LoadInstallmentsAsync(
        IUnitOfWork unitOfWork,
        string userId,
        CreditCardTransaction transaction)
    {
        var parentId = transaction.ParentTransactionId ?? transaction.Id;
        var siblings = await unitOfWork.CreditCardTransactions.GetByParentAsync(userId, parentId) ?? [];

        var installments = new List<CreditCardTransaction> { transaction };
        if (transaction.ParentTransactionId is not null)
        {
            var parent = await unitOfWork.CreditCardTransactions.GetByIdAsync(parentId);
            if (parent is not null && !parent.IsDeleted && parent.UserId == userId)
                installments.Add(parent);
        }

        installments.AddRange(siblings.Where(sibling => sibling.Id != transaction.Id && !sibling.IsDeleted));
        return installments.DistinctBy(item => item.Id).ToList();
    }
}
