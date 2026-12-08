using NSubstitute;
using Xunit;
using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.Services;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Interfaces;
using MoneyManager.Observability;

namespace MoneyManager.Tests.Application.Services;

public class CreditCardTransactionServiceTests
{
    private readonly IUnitOfWork _unitOfWorkMock;
    private readonly ICreditCardRepository _cardRepo;
    private readonly ICreditCardInvoiceRepository _invoiceRepo;
    private readonly ICreditCardTransactionRepository _ccTransactionRepo;
    private readonly IRepository<Category> _categoryRepo;
    private readonly ICreditCardInvoiceService _invoiceServiceMock;
    private readonly CreditCardTransactionService _service;

    private const string UserId = "user1";

    public CreditCardTransactionServiceTests()
    {
        _unitOfWorkMock = Substitute.For<IUnitOfWork>();
        _cardRepo = Substitute.For<ICreditCardRepository>();
        _invoiceRepo = Substitute.For<ICreditCardInvoiceRepository>();
        _ccTransactionRepo = Substitute.For<ICreditCardTransactionRepository>();
        _categoryRepo = Substitute.For<IRepository<Category>>();
        _invoiceServiceMock = Substitute.For<ICreditCardInvoiceService>();

        _unitOfWorkMock.CreditCards.Returns(_cardRepo);
        _unitOfWorkMock.CreditCardInvoices.Returns(_invoiceRepo);
        _unitOfWorkMock.CreditCardTransactions.Returns(_ccTransactionRepo);
        _unitOfWorkMock.Categories.Returns(_categoryRepo);
        _categoryRepo.GetAllAsync().Returns(new List<Category>());
        _ccTransactionRepo.AddAsync(Arg.Any<CreditCardTransaction>()).Returns(x => x.Arg<CreditCardTransaction>());

        _service = new CreditCardTransactionService(
            _unitOfWorkMock,
            _invoiceServiceMock,
            Substitute.For<IProcessLogger>());
    }

    private static CreditCard MakeCard(string id = "card1") => new()
    {
        Id = id,
        UserId = UserId,
        Name = "Cartão Teste",
        ClosingDay = 15,
        BillingDueDay = 22
    };

    private CreditCard SetupCardWithOpenInvoice(out CreditCardInvoice invoice)
    {
        var card = MakeCard();
        _cardRepo.GetByIdAsync(card.Id).Returns(card);

        var openInvoice = new CreditCardInvoice
        {
            Id = "inv-open",
            UserId = UserId,
            CreditCardId = card.Id,
            Status = InvoiceStatus.Open,
            ClosingDate = DateTime.UtcNow.AddDays(60) // longe da data de compra: não dispara redirecionamento
        };
        invoice = openInvoice;

        _invoiceServiceMock.EnsureCurrentOpenInvoiceAsync(UserId, card).Returns(openInvoice);
        _invoiceServiceMock
            .GetOrCreateInvoiceAsync(UserId, card, Arg.Any<string>(), Arg.Any<InvoiceStatus>())
            .Returns(openInvoice);

        return card;
    }

    [Fact]
    public async Task CreateAsync_WithUnknownCard_ShouldThrowKeyNotFound()
    {
        _cardRepo.GetByIdAsync("card1").Returns((CreditCard?)null);

        await Assert.ThrowsAsync<KeyNotFoundException>(() => _service.CreateAsync(UserId,
            new CreateCreditCardTransactionRequestDto { CreditCardId = "card1", TotalAmount = 100m }));
    }

    [Fact]
    public async Task CreateAsync_SingleInstallment_ShouldCreateOneTransaction()
    {
        SetupCardWithOpenInvoice(out var invoice);

        var result = (await _service.CreateAsync(UserId, new CreateCreditCardTransactionRequestDto
        {
            CreditCardId = "card1",
            Description = "Compra única",
            TotalAmount = 150m,
            TotalInstallments = 1,
            PurchaseDate = DateTime.UtcNow
        })).ToList();

        Assert.Single(result);
        Assert.Equal(150m, result[0].InstallmentAmount);
        Assert.Equal(1, result[0].InstallmentNumber);
        Assert.Null(result[0].ParentTransactionId);
        await _ccTransactionRepo.Received(1).AddAsync(Arg.Any<CreditCardTransaction>());
        await _invoiceServiceMock.Received(1).RecalculateTotalAsync(UserId, invoice.Id);
    }

    [Fact]
    public async Task CreateAsync_WithThreeInstallments_ShouldDistributeRoundingOnLastInstallment()
    {
        SetupCardWithOpenInvoice(out _);

        var result = (await _service.CreateAsync(UserId, new CreateCreditCardTransactionRequestDto
        {
            CreditCardId = "card1",
            Description = "Parcelado",
            TotalAmount = 100m,
            TotalInstallments = 3,
            PurchaseDate = DateTime.UtcNow
        })).ToList();

        Assert.Equal(3, result.Count);
        Assert.Equal(33.33m, result[0].InstallmentAmount);
        Assert.Equal(33.33m, result[1].InstallmentAmount);
        Assert.Equal(33.34m, result[2].InstallmentAmount); // resto do arredondamento
        Assert.Equal(100m, result.Sum(r => r.InstallmentAmount));

        // Primeira parcela é a "pai" das demais
        Assert.Null(result[0].ParentTransactionId);
        Assert.All(result.Skip(1), r => Assert.Equal(result[0].Id, r.ParentTransactionId));
    }

    [Fact]
    public async Task CreateAsync_Refund_ShouldCreateSingleNegativeTransaction()
    {
        SetupCardWithOpenInvoice(out _);

        var result = (await _service.CreateAsync(UserId, new CreateCreditCardTransactionRequestDto
        {
            CreditCardId = "card1",
            Description = "Estorno",
            TotalAmount = 80m,
            TotalInstallments = 4, // ignorado para estorno
            IsRefund = true,
            PurchaseDate = DateTime.UtcNow
        })).ToList();

        Assert.Single(result);
        Assert.Equal(-80m, result[0].InstallmentAmount);
        Assert.Equal("Refund", result[0].Type);
    }

    [Fact]
    public async Task CreateAsync_ManualSourceOnClosedInvoice_ShouldThrowInvalidOperation()
    {
        var card = MakeCard();
        _cardRepo.GetByIdAsync(card.Id).Returns(card);

        var closedInvoice = new CreditCardInvoice
        {
            Id = "inv-closed",
            UserId = UserId,
            CreditCardId = card.Id,
            Status = InvoiceStatus.Closed,
            ClosingDate = DateTime.UtcNow.AddDays(-30) // diferente da data de compra: não redireciona
        };
        _invoiceServiceMock.EnsureCurrentOpenInvoiceAsync(UserId, card).Returns(closedInvoice);
        _invoiceServiceMock
            .GetOrCreateInvoiceAsync(UserId, card, Arg.Any<string>(), Arg.Any<InvoiceStatus>())
            .Returns(closedInvoice);

        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.CreateAsync(UserId,
            new CreateCreditCardTransactionRequestDto
            {
                CreditCardId = "card1",
                TotalAmount = 100m,
                Source = "manual",
                PurchaseDate = DateTime.UtcNow
            }));
    }

    // --- Origem invoice_import (confirmação de importação de fatura) ---

    private CreditCard SetupInvoicesPerMonth(InvoiceStatus status, List<(string Month, InvoiceStatus Status)> requested)
    {
        var card = MakeCard();
        _cardRepo.GetByIdAsync(card.Id).Returns(card);
        _invoiceServiceMock.EnsureCurrentOpenInvoiceAsync(UserId, card)
            .Returns(new CreditCardInvoice { Id = "inv-current", Status = InvoiceStatus.Open });
        _invoiceServiceMock
            .GetOrCreateInvoiceAsync(UserId, card, Arg.Any<string>(), Arg.Any<InvoiceStatus>())
            .Returns(ci =>
            {
                var month = ci.ArgAt<string>(2);
                requested.Add((month, ci.ArgAt<InvoiceStatus>(3)));
                // Mesmo dia de fechamento da compra: garante que o redirecionamento do fluxo manual não se aplica
                return new CreditCardInvoice { Id = $"inv-{month}", ReferenceMonth = month, Status = status, ClosingDate = new DateTime(2026, 10, 3) };
            });
        return card;
    }

    [Fact]
    public async Task CreateAsync_InvoiceImportFromInstallmentX_ShouldCreateOnlyXToNStartingOnTargetMonth()
    {
        // Arrange
        var requested = new List<(string Month, InvoiceStatus Status)>();
        SetupInvoicesPerMonth(InvoiceStatus.Closed, requested);
        var added = new List<CreditCardTransaction>();
        _ccTransactionRepo.AddAsync(Arg.Do<CreditCardTransaction>(t => added.Add(t)));

        // Act
        var result = (await _service.CreateAsync(UserId, new CreateCreditCardTransactionRequestDto
        {
            CreditCardId = "card1",
            Description = "Notebook",
            TotalAmount = 1000m,
            TotalInstallments = 10,
            PurchaseDate = new DateTime(2026, 3, 3, 0, 0, 0, DateTimeKind.Utc),
            Source = CreditCardTransactionService.InvoiceImportSource,
            TargetReferenceMonth = "2026-10",
            FirstInstallmentNumber = 8,
            InvoiceImportId = "import-1",
            ImportFingerprint = "fp-1"
        })).ToList();

        // Assert
        Assert.Equal([8, 9, 10], result.Select(r => r.InstallmentNumber));
        Assert.All(result, r => Assert.Equal(100m, r.InstallmentAmount));
        Assert.Equal(["inv-2026-10", "inv-2026-11", "inv-2026-12"], result.Select(r => r.InvoiceId));
        Assert.Null(result[0].ParentTransactionId);
        Assert.All(result.Skip(1), r => Assert.Equal(result[0].Id, r.ParentTransactionId));
        Assert.All(added, t => Assert.Equal("invoice_import", t.Source));
        Assert.All(added, t => Assert.Equal("import-1", t.InvoiceImportId));
        Assert.Equal(["fp-1", null, null], added.Select(t => t.ImportFingerprint));
        await _invoiceServiceMock.Received(3).RecalculateTotalAsync(UserId, Arg.Any<string>());
    }

    [Fact]
    public async Task CreateAsync_InvoiceImportOnPastMonth_ShouldCreateMissingInvoiceAsClosed()
    {
        // Arrange
        var requested = new List<(string Month, InvoiceStatus Status)>();
        SetupInvoicesPerMonth(InvoiceStatus.Closed, requested);
        var pastMonth = CreditCardDateUtils.FormatReferenceMonth(DateTime.UtcNow.AddMonths(-2));

        // Act
        await _service.CreateAsync(UserId, new CreateCreditCardTransactionRequestDto
        {
            CreditCardId = "card1",
            Description = "Mercado",
            TotalAmount = 50m,
            PurchaseDate = DateTime.UtcNow.AddMonths(-2),
            Source = CreditCardTransactionService.InvoiceImportSource,
            TargetReferenceMonth = pastMonth
        });

        // Assert
        Assert.Equal([(pastMonth, InvoiceStatus.Closed)], requested);
    }

    [Theory]
    [InlineData(InvoiceStatus.Paid)]
    [InlineData(InvoiceStatus.Overdue)]
    public async Task CreateAsync_InvoiceImport_ShouldAcceptPaidAndOverdueInvoices(InvoiceStatus status)
    {
        // Arrange
        SetupInvoicesPerMonth(status, []);

        // Act
        var result = (await _service.CreateAsync(UserId, new CreateCreditCardTransactionRequestDto
        {
            CreditCardId = "card1",
            Description = "Mercado",
            TotalAmount = 50m,
            PurchaseDate = new DateTime(2026, 9, 20, 0, 0, 0, DateTimeKind.Utc),
            Source = CreditCardTransactionService.InvoiceImportSource,
            TargetReferenceMonth = "2026-10"
        })).ToList();

        // Assert
        Assert.Equal("inv-2026-10", Assert.Single(result).InvoiceId);
    }

    [Fact]
    public async Task CreateAsync_ManualSource_ShouldIgnoreInvoiceImportOptions()
    {
        // Arrange
        SetupCardWithOpenInvoice(out _);
        var added = new List<CreditCardTransaction>();
        _ccTransactionRepo.AddAsync(Arg.Do<CreditCardTransaction>(t => added.Add(t)));

        // Act
        var result = (await _service.CreateAsync(UserId, new CreateCreditCardTransactionRequestDto
        {
            CreditCardId = "card1",
            Description = "Parcelado",
            TotalAmount = 300m,
            TotalInstallments = 3,
            PurchaseDate = DateTime.UtcNow,
            Source = "manual",
            TargetReferenceMonth = "2020-01",
            FirstInstallmentNumber = 3,
            InvoiceImportId = "import-1",
            ImportFingerprint = "fp-1"
        })).ToList();

        // Assert
        Assert.Equal([1, 2, 3], result.Select(r => r.InstallmentNumber));
        Assert.All(added, t => Assert.Null(t.InvoiceImportId));
        Assert.All(added, t => Assert.Null(t.ImportFingerprint));
        await _invoiceServiceMock.DidNotReceive()
            .GetOrCreateInvoiceAsync(UserId, Arg.Any<CreditCard>(), "2020-01", Arg.Any<InvoiceStatus>());
    }

    [Fact]
    public async Task CreateAsync_BankSyncOnClosedInvoice_ShouldStillBeAccepted()
    {
        // Arrange
        SetupInvoicesPerMonth(InvoiceStatus.Closed, []);

        // Act
        var result = await _service.CreateAsync(UserId, new CreateCreditCardTransactionRequestDto
        {
            CreditCardId = "card1",
            Description = "Compra sync",
            TotalAmount = 40m,
            PurchaseDate = new DateTime(2026, 9, 20, 0, 0, 0, DateTimeKind.Utc),
            Source = "bank_sync"
        });

        // Assert
        Assert.Single(result);
    }

    [Fact]
    public async Task GetAllAsync_ShouldMapCardCurrencyAndCategory()
    {
        var card = MakeCard();
        _cardRepo.GetByUserAsync(UserId).Returns(new List<CreditCard> { card });
        _categoryRepo.GetAllAsync().Returns(new List<Category>
        {
            new() { Id = "cat1", UserId = UserId, Name = "Lazer", Color = "#00ff00" }
        });
        _ccTransactionRepo.GetByUserAsync(UserId).Returns(new List<CreditCardTransaction>
        {
            new() { UserId = UserId, CreditCardId = card.Id, CategoryId = "cat1", Description = "Cinema" }
        });

        var result = (await _service.GetAllAsync(UserId)).ToList();

        Assert.Single(result);
        Assert.Equal("Lazer", result[0].CategoryName);
        Assert.Equal("BRL", result[0].Currency);
    }

    [Fact]
    public async Task GetAllAsync_WithoutTransactions_ShouldReturnEmpty()
    {
        _ccTransactionRepo.GetByUserAsync(UserId).Returns(new List<CreditCardTransaction>());

        var result = await _service.GetAllAsync(UserId);

        Assert.Empty(result);
    }

    [Fact]
    public async Task GetByCardAsync_WithUnknownCard_ShouldThrowKeyNotFound()
    {
        _cardRepo.GetByIdAsync("card1").Returns((CreditCard?)null);

        await Assert.ThrowsAsync<KeyNotFoundException>(() => _service.GetByCardAsync(UserId, "card1"));
    }

    [Fact]
    public async Task UpdateAsync_WithOpenInvoice_ShouldUpdateFieldsAndRecalculate()
    {
        var card = MakeCard();
        _cardRepo.GetByUserAsync(UserId).Returns(new List<CreditCard> { card });

        var transaction = new CreditCardTransaction
        {
            Id = "tx1",
            UserId = UserId,
            CreditCardId = card.Id,
            InvoiceId = "inv1",
            Description = "Original",
            TotalAmount = 100m,
            InstallmentAmount = 100m,
            InstallmentNumber = 1,
            TotalInstallments = 1
        };
        _ccTransactionRepo.GetByIdAsync("tx1").Returns(transaction);
        _ccTransactionRepo.GetByParentAsync(UserId, "tx1").Returns(new List<CreditCardTransaction>());
        _invoiceRepo.GetByIdAsync("inv1").Returns(new CreditCardInvoice
        {
            Id = "inv1",
            UserId = UserId,
            Status = InvoiceStatus.Open
        });

        var result = (await _service.UpdateAsync(UserId, "tx1", new UpdateCreditCardTransactionRequestDto
        {
            Description = "Atualizada",
            TotalAmount = 200m,
            PurchaseDate = DateTime.UtcNow
        })).ToList();

        Assert.Single(result);
        Assert.Equal("Atualizada", transaction.Description);
        Assert.Equal(200m, transaction.TotalAmount);
        Assert.Equal(200m, transaction.InstallmentAmount);
        await _ccTransactionRepo.Received(1).UpdateAsync(transaction);
        await _invoiceServiceMock.Received(1).RecalculateTotalAsync(UserId, "inv1");
    }

    [Fact]
    public async Task UpdateAsync_WithClosedInvoice_ShouldThrowInvalidOperation()
    {
        var transaction = new CreditCardTransaction
        {
            Id = "tx1",
            UserId = UserId,
            InvoiceId = "inv1"
        };
        _ccTransactionRepo.GetByIdAsync("tx1").Returns(transaction);
        _ccTransactionRepo.GetByParentAsync(UserId, "tx1").Returns(new List<CreditCardTransaction>());
        _invoiceRepo.GetByIdAsync("inv1").Returns(new CreditCardInvoice
        {
            Id = "inv1",
            UserId = UserId,
            Status = InvoiceStatus.Closed
        });

        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.UpdateAsync(UserId, "tx1",
            new UpdateCreditCardTransactionRequestDto { Description = "x", TotalAmount = 10m }));
    }

    [Fact]
    public async Task UpdateAsync_WithUnknownTransaction_ShouldThrowKeyNotFound()
    {
        _ccTransactionRepo.GetByIdAsync("tx1").Returns((CreditCardTransaction?)null);

        await Assert.ThrowsAsync<KeyNotFoundException>(() => _service.UpdateAsync(UserId, "tx1",
            new UpdateCreditCardTransactionRequestDto()));
    }

    // --- Troca só de categoria (especificação 010) ---

    /// <summary>Compra de 3 parcelas: a mãe numa fatura paga, a segunda numa fechada e a terceira aberta.</summary>
    private List<CreditCardTransaction> SetupPurchaseAcrossClosedInvoices()
    {
        var purchaseDate = new DateTime(2026, 9, 10, 0, 0, 0, DateTimeKind.Utc);
        var installments = Enumerable.Range(1, 3).Select(number => new CreditCardTransaction
        {
            Id = $"tx{number}",
            UserId = UserId,
            InvoiceId = $"inv{number}",
            CategoryId = "cat-old",
            Description = "NOTEBOOK",
            PurchaseDate = purchaseDate,
            TotalAmount = 3000m,
            InstallmentAmount = 1000m,
            InstallmentNumber = number,
            TotalInstallments = 3,
            ParentTransactionId = number == 1 ? null : "tx1"
        }).ToList();

        foreach (var installment in installments)
            _ccTransactionRepo.GetByIdAsync(installment.Id).Returns(installment);
        _ccTransactionRepo.GetByParentAsync(UserId, "tx1").Returns(installments.Skip(1).ToList());
        return installments;
    }

    [Fact]
    public async Task UpdateCategoryAsync_WithClosedAndPaidInvoices_ShouldChangeOnlyCategoryOfEveryInstallment()
    {
        // Arrange
        var installments = SetupPurchaseAcrossClosedInvoices();

        // Act: a partir de qualquer parcela
        await _service.UpdateCategoryAsync(UserId, "tx2", "cat-new");

        // Assert: todas as parcelas com a nova categoria; valor, parcela, data e descrição intactos
        Assert.All(installments, installment =>
        {
            Assert.Equal("cat-new", installment.CategoryId);
            Assert.Equal(3000m, installment.TotalAmount);
            Assert.Equal(1000m, installment.InstallmentAmount);
            Assert.Equal("NOTEBOOK", installment.Description);
            Assert.Equal(new DateTime(2026, 9, 10, 0, 0, 0, DateTimeKind.Utc), installment.PurchaseDate);
        });
        await _ccTransactionRepo.Received(3).UpdateAsync(Arg.Any<CreditCardTransaction>());
        await _unitOfWorkMock.Received(1).SaveChangesAsync();

        // Assert: as faturas não são lidas nem recalculadas
        await _invoiceRepo.DidNotReceiveWithAnyArgs().GetByIdAsync(default!);
        await _invoiceServiceMock.DidNotReceiveWithAnyArgs().RecalculateTotalAsync(default!, default!);
    }

    [Fact]
    public async Task UpdateCategoryAsync_ShouldSkipDeletedInstallments()
    {
        // Arrange
        var installments = SetupPurchaseAcrossClosedInvoices();
        installments[2].IsDeleted = true;

        // Act
        await _service.UpdateCategoryAsync(UserId, "tx1", "cat-new");

        // Assert
        Assert.Equal("cat-old", installments[2].CategoryId);
        await _ccTransactionRepo.Received(2).UpdateAsync(Arg.Any<CreditCardTransaction>());
    }

    [Fact]
    public async Task UpdateCategoryAsync_WithPurchaseOfOtherUserOrDeleted_ShouldThrowKeyNotFound()
    {
        // Arrange
        var installments = SetupPurchaseAcrossClosedInvoices();
        installments[0].UserId = "other-user";
        installments[1].IsDeleted = true;

        // Act & Assert
        await Assert.ThrowsAsync<KeyNotFoundException>(() => _service.UpdateCategoryAsync(UserId, "tx1", "cat-new"));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => _service.UpdateCategoryAsync(UserId, "tx2", "cat-new"));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => _service.UpdateCategoryAsync(UserId, "missing", "cat-new"));
        await _ccTransactionRepo.DidNotReceiveWithAnyArgs().UpdateAsync(default!);
    }

    [Fact]
    public async Task UpdateAsync_FromTheScreen_ShouldStillRefuseClosedInvoices()
    {
        // Arrange: a exceção vale só para a troca de categoria; a edição completa continua bloqueada
        SetupPurchaseAcrossClosedInvoices();
        _invoiceRepo.GetByIdAsync("inv1").Returns(new CreditCardInvoice { Id = "inv1", UserId = UserId, Status = InvoiceStatus.Paid });
        _invoiceRepo.GetByIdAsync("inv2").Returns(new CreditCardInvoice { Id = "inv2", UserId = UserId, Status = InvoiceStatus.Closed });
        _invoiceRepo.GetByIdAsync("inv3").Returns(new CreditCardInvoice { Id = "inv3", UserId = UserId, Status = InvoiceStatus.Open });

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.UpdateAsync(UserId, "tx3",
            new UpdateCreditCardTransactionRequestDto { CategoryId = "cat-new", Description = "NOTEBOOK", TotalAmount = 3000m }));
    }

    [Fact]
    public async Task DeleteAsync_WithParentTransaction_ShouldSoftDeleteAllInstallments()
    {
        var openInvoice = new CreditCardInvoice { Id = "inv1", UserId = UserId, Status = InvoiceStatus.Open };
        var parent = new CreditCardTransaction
        {
            Id = "tx-parent",
            UserId = UserId,
            InvoiceId = "inv1",
            InstallmentNumber = 1
        };
        var child = new CreditCardTransaction
        {
            Id = "tx-child",
            UserId = UserId,
            InvoiceId = "inv2",
            ParentTransactionId = "tx-parent",
            InstallmentNumber = 2
        };
        _ccTransactionRepo.GetByIdAsync("tx-parent").Returns(parent);
        _ccTransactionRepo.GetByParentAsync(UserId, "tx-parent").Returns(new List<CreditCardTransaction> { child });
        _invoiceRepo.GetByIdAsync("inv1").Returns(openInvoice);
        _invoiceRepo.GetByIdAsync("inv2").Returns(new CreditCardInvoice { Id = "inv2", UserId = UserId, Status = InvoiceStatus.Pending });

        await _service.DeleteAsync(UserId, "tx-parent");

        Assert.True(parent.IsDeleted);
        Assert.True(child.IsDeleted);
        await _invoiceServiceMock.Received(1).RecalculateTotalAsync(UserId, "inv1");
        await _invoiceServiceMock.Received(1).RecalculateTotalAsync(UserId, "inv2");
    }

    [Fact]
    public async Task DeleteAsync_WithClosedInvoice_ShouldThrowInvalidOperation()
    {
        var transaction = new CreditCardTransaction { Id = "tx1", UserId = UserId, InvoiceId = "inv1" };
        _ccTransactionRepo.GetByIdAsync("tx1").Returns(transaction);
        _ccTransactionRepo.GetByParentAsync(UserId, "tx1").Returns(new List<CreditCardTransaction>());
        _invoiceRepo.GetByIdAsync("inv1").Returns(new CreditCardInvoice
        {
            Id = "inv1",
            UserId = UserId,
            Status = InvoiceStatus.Paid
        });

        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.DeleteAsync(UserId, "tx1"));
        Assert.False(transaction.IsDeleted);
    }

    [Fact]
    public async Task DeleteAsync_WithUnknownTransaction_ShouldThrowKeyNotFound()
    {
        _ccTransactionRepo.GetByIdAsync("tx1").Returns((CreditCardTransaction?)null);

        await Assert.ThrowsAsync<KeyNotFoundException>(() => _service.DeleteAsync(UserId, "tx1"));
    }

    [Fact]
    public async Task DeleteAsync_OfTransactionFromAnotherUser_ShouldThrowKeyNotFound()
    {
        _ccTransactionRepo.GetByIdAsync("tx1")
            .Returns(new CreditCardTransaction { Id = "tx1", UserId = "other-user", InvoiceId = "inv1" });

        await Assert.ThrowsAsync<KeyNotFoundException>(() => _service.DeleteAsync(UserId, "tx1"));
    }

    [Fact]
    public async Task GetByIdAsync_OwnTransaction_ShouldReturnDtoWithPurchaseDate()
    {
        // Arrange
        var card = MakeCard();
        var purchaseDate = DateTime.UtcNow.Date.AddDays(-60);
        _ccTransactionRepo.GetByIdAsync("tx1").Returns(new CreditCardTransaction
        {
            Id = "tx1",
            UserId = UserId,
            CreditCardId = card.Id,
            InvoiceId = "inv1",
            PurchaseDate = purchaseDate
        });
        _cardRepo.GetByUserAsync(UserId).Returns(new List<CreditCard> { card });

        // Act
        var result = await _service.GetByIdAsync(UserId, "tx1");

        // Assert
        Assert.Equal("tx1", result.Id);
        Assert.Equal(purchaseDate, result.PurchaseDate);
    }

    [Fact]
    public async Task GetByIdAsync_OtherUsersTransaction_ShouldThrowKeyNotFound()
    {
        // Arrange
        _ccTransactionRepo.GetByIdAsync("tx1")
            .Returns(new CreditCardTransaction { Id = "tx1", UserId = "other-user", InvoiceId = "inv1" });

        // Act & Assert
        await Assert.ThrowsAsync<KeyNotFoundException>(() => _service.GetByIdAsync(UserId, "tx1"));
    }

    [Fact]
    public async Task GetByIdAsync_DeletedTransaction_ShouldThrowKeyNotFound()
    {
        // Arrange
        _ccTransactionRepo.GetByIdAsync("tx1")
            .Returns(new CreditCardTransaction { Id = "tx1", UserId = UserId, InvoiceId = "inv1", IsDeleted = true });

        // Act & Assert
        await Assert.ThrowsAsync<KeyNotFoundException>(() => _service.GetByIdAsync(UserId, "tx1"));
    }
}
