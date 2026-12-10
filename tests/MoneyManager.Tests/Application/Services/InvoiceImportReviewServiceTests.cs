using MoneyManager.Application.Services;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Interfaces;
using NSubstitute;
using Xunit;

namespace MoneyManager.Tests.Application.Services;

public class InvoiceImportReviewServiceTests
{
    private const string UserId = "user-1";
    private static readonly DateOnly Today = new(2026, 11, 9);

    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly IRepository<Category> _categories = Substitute.For<IRepository<Category>>();
    private readonly ICreditCardInvoiceImportRepository _imports = Substitute.For<ICreditCardInvoiceImportRepository>();
    private readonly IUserRepository _users = Substitute.For<IUserRepository>();
    private readonly ICreditCardTransactionRepository _transactions = Substitute.For<ICreditCardTransactionRepository>();
    private readonly ICreditCardInvoiceRepository _invoices = Substitute.For<ICreditCardInvoiceRepository>();
    private readonly InvoiceImportReviewService _service;

    private readonly CreditCard _card = new() { Id = "card-1", UserId = UserId, ClosingDay = 2, BillingDueDay = 10 };

    public InvoiceImportReviewServiceTests()
    {
        _unitOfWork.Categories.Returns(_categories);
        _unitOfWork.CreditCardInvoiceImports.Returns(_imports);
        _unitOfWork.Users.Returns(_users);
        _unitOfWork.CreditCardTransactions.Returns(_transactions);
        _unitOfWork.CreditCardInvoices.Returns(_invoices);
        _transactions.GetByCardAsync(UserId, "card-1").Returns([]);
        _transactions.GetByUserAsync(UserId).Returns([]);
        _categories.GetByUserIdAsync(UserId).Returns([]);
        _users.GetByIdAsync(UserId).Returns(new User { Id = UserId, Name = "Usuário Sem Fatura" });
        _service = new InvoiceImportReviewService(_unitOfWork);
    }

    // --- Helpers ---

    private static InvoiceDocumentDateDto D(int year, int month, int day) => new(day, month, year);
    private static InvoiceDocumentDateDto NoYear(int month, int day) => new(day, month, null);

    private static InvoiceDocumentItemDto Item(
        InvoiceDocumentDateDto? date,
        string description = "MERCADO",
        decimal? amount = 100m,
        int? installment = null,
        int? total = null,
        string? holder = null,
        InvoiceImportHolderType holderType = InvoiceImportHolderType.Unknown,
        string? card = null,
        CreditCardTransactionType type = CreditCardTransactionType.Purchase,
        string? category = null) =>
        new(date, description, amount, type, installment, total, holder, holderType, card,
            InvoiceImportCardType.Unknown, null, category, 0.9m, null);

    private static InvoiceDocumentAnalysisResultDto Analysis(
        InvoiceDocumentDateDto? closing,
        InvoiceDocumentDateDto? due,
        params InvoiceDocumentItemDto[] items) =>
        new(new InvoiceDocumentInfoDto("Banco X", "6720", closing, due, 500m, false), items, []);

    // Fatura padrão: fecha 02/11/2026 e vence 10/11/2026, igual ao cadastro do cartão
    private static InvoiceDocumentAnalysisResultDto StandardAnalysis(params InvoiceDocumentItemDto[] items) =>
        Analysis(D(2026, 11, 2), D(2026, 11, 10), items);

    private Task<InvoiceImportReviewResult> Build(InvoiceDocumentAnalysisResultDto analysis, DateOnly? today = null, CreditCard? card = null) =>
        _service.BuildReviewAsync(UserId, card ?? _card, analysis, today ?? Today);

    // --- Caminho feliz ---

    [Fact]
    public async Task BuildReviewAsync_WithClosedInvoice_ShouldBuildReview()
    {
        // Arrange
        var expense = new Category { Id = "cat-food", UserId = UserId, Name = "Alimentação", Type = CategoryType.Expense };
        var income = new Category { Id = "cat-income", UserId = UserId, Name = "Compras", Type = CategoryType.Income };
        _categories.GetByUserIdAsync(UserId).Returns([expense, income]);
        var analysis = StandardAnalysis(
            Item(D(2026, 10, 20), "MERCADO BOM", 150.5m, category: "alimentacao"),
            Item(D(2026, 10, 21), "LOJA", 80m, category: "Compras"));

        // Act
        var result = await Build(analysis);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Null(result.FailureMessage);
        Assert.Equal("2026-11", result.ReferenceMonth);
        Assert.Equal(new DateTime(2026, 11, 2), result.Invoice!.ClosingDate);
        Assert.False(result.Invoice.ClosingDateCalculated);
        Assert.Equal(new DateTime(2026, 11, 10), result.Invoice.DueDate);
        Assert.Equal("2026-11", result.Invoice.ReferenceMonth);
        Assert.Empty(result.Warnings);
        Assert.Empty(result.Holders);
        Assert.All(result.Items, i => Assert.True(i.IsSelectedByDefault));
        Assert.All(result.Items, i => Assert.Empty(i.Warnings));
        Assert.Equal("cat-food", result.Items[0].CategoryId);
        Assert.Null(result.Items[1].CategoryId); // categoria de receita não é associada
        Assert.Equal(new DateTime(2026, 10, 20), result.Items[0].Date);
    }

    [Fact]
    public async Task BuildReviewAsync_WithIssuesFromAi_ShouldAddInformationalWarnings()
    {
        // Arrange
        var analysis = StandardAnalysis(Item(D(2026, 10, 20))) with { Issues = ["Página 2 ilegível"] };

        // Act
        var result = await Build(analysis);

        // Assert
        var warning = Assert.Single(result.Warnings);
        Assert.Equal(InvoiceImportWarningCode.UnreadableContent, warning.Code);
        Assert.Equal("Página 2 ilegível", warning.Message);
        Assert.False(warning.IsBlocking);
    }

    // --- Fatura fechada ---

    [Fact]
    public async Task BuildReviewAsync_WhenDocumentDeclaresOpenOrPartial_ShouldFail()
    {
        // Arrange
        var analysis = StandardAnalysis(Item(D(2026, 10, 20)));
        analysis = analysis with { Invoice = analysis.Invoice with { IsOpenOrPartial = true } };

        // Act
        var result = await Build(analysis);

        // Assert
        Assert.False(result.IsSuccess);
        Assert.Equal(InvoiceImportReviewService.NotClosedMessage, result.FailureMessage);
        Assert.Empty(result.Items);
    }

    [Fact]
    public async Task BuildReviewAsync_WhenClosingIsAfterToday_ShouldFail()
    {
        // Arrange
        var analysis = Analysis(D(2026, 11, 10), D(2026, 11, 18), Item(D(2026, 11, 1)));

        // Act
        var result = await Build(analysis);

        // Assert
        Assert.False(result.IsSuccess);
        Assert.Equal(InvoiceImportReviewService.NotClosedMessage, result.FailureMessage);
    }

    [Fact]
    public async Task BuildReviewAsync_WhenClosingIsToday_ShouldSucceed()
    {
        // Arrange
        var card = new CreditCard { Id = "card-1", UserId = UserId, ClosingDay = 9, BillingDueDay = 17 };
        var analysis = Analysis(D(2026, 11, 9), D(2026, 11, 17), Item(D(2026, 11, 1)));

        // Act
        var result = await Build(analysis, card: card);

        // Assert
        Assert.True(result.IsSuccess);
    }

    [Fact]
    public async Task BuildReviewAsync_WithoutClosingDate_ShouldCalculateFromDueDateAndWarn()
    {
        // Arrange — caso do .xlsx do Itaú: só vencimento
        var analysis = Analysis(null, D(2026, 11, 10), Item(D(2026, 10, 20)));

        // Act
        var result = await Build(analysis);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal("2026-11", result.ReferenceMonth);
        Assert.Equal(new DateTime(2026, 11, 2), result.Invoice!.ClosingDate);
        Assert.True(result.Invoice.ClosingDateCalculated);
        var warning = Assert.Single(result.Warnings);
        Assert.Equal(InvoiceImportWarningCode.ClosingDateCalculated, warning.Code);
        Assert.False(warning.IsBlocking);
    }

    [Fact]
    public async Task BuildReviewAsync_WithoutClosingAndWithDueInNextMonth_ShouldUseCardSchedule()
    {
        // Arrange — cartão fecha dia 25 e vence dia 5 do mês seguinte
        var card = new CreditCard { Id = "card-1", UserId = UserId, ClosingDay = 25, BillingDueDay = 5 };
        var analysis = Analysis(null, D(2026, 11, 5), Item(D(2026, 10, 20)));

        // Act
        var result = await Build(analysis, card: card);

        // Assert
        Assert.Equal("2026-10", result.ReferenceMonth);
        Assert.Equal(new DateTime(2026, 10, 25), result.Invoice!.ClosingDate);
    }

    [Fact]
    public async Task BuildReviewAsync_WithoutClosingAndDue_ShouldUseLatestItemDate()
    {
        // Arrange
        var analysis = Analysis(null, null, Item(D(2026, 9, 28)), Item(D(2026, 10, 30)));

        // Act
        var result = await Build(analysis);

        // Assert — 30/10 com fechamento dia 2 pertence à fatura de novembro
        Assert.True(result.IsSuccess);
        Assert.Equal("2026-11", result.ReferenceMonth);
        Assert.True(result.Invoice!.ClosingDateCalculated);
    }

    [Fact]
    public async Task BuildReviewAsync_WithoutAnyDate_ShouldFailWithUnknownReferenceMonth()
    {
        // Arrange
        var analysis = Analysis(null, null, Item(null));

        // Act
        var result = await Build(analysis);

        // Assert
        Assert.False(result.IsSuccess);
        Assert.Equal(InvoiceImportReviewService.UnknownReferenceMonthMessage, result.FailureMessage);
    }

    [Fact]
    public async Task BuildReviewAsync_WithoutItems_ShouldFail()
    {
        // Act
        var result = await Build(StandardAnalysis());

        // Assert
        Assert.False(result.IsSuccess);
        Assert.Equal(InvoiceImportReviewService.NoItemsMessage, result.FailureMessage);
    }

    // --- Datas sem ano ---

    [Fact]
    public async Task BuildReviewAsync_WithItemDateWithoutYear_ShouldAssumeCurrentYear()
    {
        // Act
        var result = await Build(StandardAnalysis(Item(NoYear(10, 20))));

        // Assert
        Assert.Equal(new DateTime(2026, 10, 20), result.Items[0].Date);
    }

    [Fact]
    public async Task BuildReviewAsync_WhenDateWithoutYearFallsAfterClosing_ShouldUsePreviousYear()
    {
        // Arrange — virada de ano: hoje 05/01/2027, fatura fechou em 28/12/2026
        var card = new CreditCard { Id = "card-1", UserId = UserId, ClosingDay = 28, BillingDueDay = 5 };
        var analysis = Analysis(D(2026, 12, 28), D(2027, 1, 5), Item(NoYear(12, 20)), Item(NoYear(1, 2)));

        // Act
        var result = await Build(analysis, today: new DateOnly(2027, 1, 5), card: card);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal("2026-12", result.ReferenceMonth);
        Assert.Equal(new DateTime(2026, 12, 20), result.Items[0].Date);
        // 02/01/2027 cairia depois do fechamento → 02/01/2026, fora dos 60 dias
        Assert.Equal(new DateTime(2026, 1, 2), result.Items[1].Date);
        Assert.Contains(InvoiceImportWarningCode.OutOfAllowedPeriod, result.Items[1].Warnings);
    }

    [Fact]
    public async Task BuildReviewAsync_WithClosingWithoutYear_ShouldResolveToLastOccurrence()
    {
        // Arrange — hoje 05/01/2027, fechamento "28/12" sem ano
        var card = new CreditCard { Id = "card-1", UserId = UserId, ClosingDay = 28, BillingDueDay = 5 };
        var analysis = Analysis(NoYear(12, 28), NoYear(1, 5), Item(NoYear(12, 20)));

        // Act
        var result = await Build(analysis, today: new DateOnly(2027, 1, 5), card: card);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal(new DateTime(2026, 12, 28), result.Invoice!.ClosingDate);
        Assert.Equal(new DateTime(2027, 1, 5), result.Invoice.DueDate);
        Assert.Empty(result.Warnings);
    }

    // --- Regras de item ---

    [Fact]
    public async Task BuildReviewAsync_WithItemAfterClosingOrToday_ShouldBlockAsFutureDate()
    {
        // Act
        var result = await Build(StandardAnalysis(Item(D(2026, 11, 5)), Item(D(2026, 11, 20))));

        // Assert
        Assert.All(result.Items, i =>
        {
            Assert.Contains(InvoiceImportWarningCode.FutureDate, i.Warnings);
            Assert.False(i.IsSelectedByDefault);
        });
    }

    [Fact]
    public async Task BuildReviewAsync_With60DayRule_ShouldAllowBoundaryAndBlockOlderItems()
    {
        // Arrange — hoje 09/11/2026 − 60 dias = 10/09/2026
        var analysis = StandardAnalysis(
            Item(D(2026, 9, 10), "LIMITE"),
            Item(D(2026, 9, 9), "ANTIGA"),
            Item(D(2026, 9, 9), "PRIMEIRA PARCELA", installment: 1, total: 10),
            Item(D(2026, 3, 1), "PARCELA ANTIGA", installment: 9, total: 10));

        // Act
        var result = await Build(analysis);

        // Assert
        Assert.Empty(result.Items[0].Warnings);
        Assert.True(result.Items[0].IsSelectedByDefault);
        Assert.Contains(InvoiceImportWarningCode.OutOfAllowedPeriod, result.Items[1].Warnings);
        Assert.False(result.Items[1].IsSelectedByDefault);
        Assert.Contains(InvoiceImportWarningCode.OutOfAllowedPeriod, result.Items[2].Warnings);
        // Parcela X > 1 é isenta dos 60 dias (data da compra original); como não há parcelamento
        // cadastrado, recebe só o alerta da Tarefa 4
        Assert.DoesNotContain(InvoiceImportWarningCode.OutOfAllowedPeriod, result.Items[3].Warnings);
        Assert.Equal([InvoiceImportWarningCode.PreviousInstallmentsNotRegistered], result.Items[3].Warnings);
        Assert.Equal(9, result.Items[3].InstallmentNumber);
        Assert.Equal(10, result.Items[3].TotalInstallments);
    }

    [Fact]
    public async Task BuildReviewAsync_WithInvalidFields_ShouldBlockAndDeselect()
    {
        // Arrange
        var analysis = StandardAnalysis(
            Item(null, "SEM DATA"),
            Item(D(2026, 10, 20), "  "),
            Item(D(2026, 10, 20), "VALOR ZERO", amount: 0m),
            Item(D(2026, 10, 20), "SEM VALOR", amount: null));

        // Act
        var result = await Build(analysis);

        // Assert
        Assert.Equal([InvoiceImportWarningCode.MissingDate], result.Items[0].Warnings);
        Assert.Equal([InvoiceImportWarningCode.MissingDescription], result.Items[1].Warnings);
        Assert.Equal([InvoiceImportWarningCode.InvalidAmount], result.Items[2].Warnings);
        Assert.Equal([InvoiceImportWarningCode.InvalidAmount], result.Items[3].Warnings);
        Assert.All(result.Items, i => Assert.False(i.IsSelectedByDefault));
    }

    [Fact]
    public async Task BuildReviewAsync_WithSingleInstallmentInfo_ShouldTreatAsCashPurchase()
    {
        // Act
        var result = await Build(StandardAnalysis(Item(D(2026, 10, 20), installment: 1, total: 1)));

        // Assert
        Assert.Null(result.Items[0].InstallmentNumber);
        Assert.Null(result.Items[0].TotalInstallments);
    }

    [Fact]
    public void ValidateItem_WithCorrectedItem_ShouldReturnNoWarnings()
    {
        // Arrange — item editado pelo usuário na revisão (uso na confirmação)
        var item = new InvoiceImportItem { Date = new DateTime(2026, 10, 1), Description = "CORRIGIDO", Amount = 10m };

        // Act
        var codes = _service.ValidateItem(item, new DateTime(2026, 11, 2), Today);

        // Assert
        Assert.Empty(codes);
    }

    [Theory]
    [InlineData(InvoiceImportWarningCode.MissingDate, true)]
    [InlineData(InvoiceImportWarningCode.FutureDate, true)]
    [InlineData(InvoiceImportWarningCode.OutOfAllowedPeriod, true)]
    [InlineData(InvoiceImportWarningCode.AlreadyImported, true)]
    [InlineData(InvoiceImportWarningCode.NotFoundInSpreadsheet, true)]
    [InlineData(InvoiceImportWarningCode.PossibleDuplicate, false)]
    [InlineData(InvoiceImportWarningCode.PreviousInstallmentsNotRegistered, false)]
    public void IsBlocking_ShouldClassifyItemCodes(InvoiceImportWarningCode code, bool expected)
    {
        Assert.Equal(expected, InvoiceImportReviewService.IsBlocking(code));
    }

    // --- Conferência com o cadastro do cartão ---

    [Theory]
    [InlineData(2, 10, 0)]   // igual ao cadastro
    [InlineData(5, 10, 1)]   // fechamento 3 dias depois → informativo
    [InlineData(6, 10, 1)]   // fechamento 4 dias depois → bloqueante
    public async Task BuildReviewAsync_ShouldCompareClosingDayWithCard(int docClosingDay, int docDueDay, int expectedWarnings)
    {
        // Arrange — cadastro: fechamento dia 2, vencimento dia 10
        var analysis = Analysis(D(2026, 11, docClosingDay), D(2026, 11, docDueDay), Item(D(2026, 10, 20)));

        // Act
        var result = await Build(analysis);

        // Assert
        var mismatches = result.Warnings.Where(w => w.Code == InvoiceImportWarningCode.ClosingDayMismatch).ToList();
        Assert.Equal(expectedWarnings, mismatches.Count);
        if (docClosingDay == 6)
        {
            Assert.True(mismatches[0].IsBlocking);
            // Mensagem com as datas completas, para a diferença de mês não ficar escondida
            Assert.Contains("06/11/2026", mismatches[0].Message);
            Assert.Contains("(dia 2) seria 02/11/2026", mismatches[0].Message);
            Assert.Contains("ajuste o cadastro", mismatches[0].Message);
        }
        else if (docClosingDay == 5)
        {
            Assert.False(mismatches[0].IsBlocking);
        }
    }

    [Fact]
    public async Task BuildReviewAsync_WithDueDayMismatchAboveTolerance_ShouldAddBlockingWarning()
    {
        // Arrange
        var analysis = Analysis(D(2026, 11, 2), D(2026, 11, 15), Item(D(2026, 10, 20)));

        // Act
        var result = await Build(analysis);

        // Assert
        var warning = Assert.Single(result.Warnings);
        Assert.Equal(InvoiceImportWarningCode.DueDayMismatch, warning.Code);
        Assert.True(warning.IsBlocking);
        Assert.Contains("vencimento", warning.Message);
    }

    // --- Categorias ---

    [Fact]
    public async Task BuildReviewAsync_WithCategoryHint_ShouldMatchUserCategoryIgnoringAccentsAndCase()
    {
        // Arrange
        _categories.GetByUserIdAsync(UserId).Returns(
            [new Category { Id = "cat-food", UserId = UserId, Name = "Alimentação", Type = CategoryType.Expense }]);
        var analysis = StandardAnalysis(Item(D(2026, 10, 20), "RESTAURANTE", category: "ALIMENTACAO"));

        // Act
        var result = await Build(analysis);

        // Assert
        Assert.Equal("cat-food", Assert.Single(result.Items).CategoryId);
    }

    [Fact]
    public async Task BuildReviewAsync_WithPreviouslyCategorizedPurchase_ShouldPreferHistoryOverAiHint()
    {
        // Arrange — o usuário já pôs a mesma compra em "Transporte"; a IA sugere "Serviços"
        _categories.GetByUserIdAsync(UserId).Returns(
        [
            new Category { Id = "cat-transport", UserId = UserId, Name = "Transporte", Type = CategoryType.Expense },
            new Category { Id = "cat-services", UserId = UserId, Name = "Serviços", Type = CategoryType.Expense }
        ]);
        _transactions.GetByUserAsync(UserId).Returns(
        [
            new CreditCardTransaction { UserId = UserId, Description = "UBER *TRIP", CategoryId = "cat-services", PurchaseDate = new DateTime(2026, 8, 1) },
            new CreditCardTransaction { UserId = UserId, Description = "Uber *Trip", CategoryId = "cat-transport", PurchaseDate = new DateTime(2026, 9, 1) }
        ]);
        var analysis = StandardAnalysis(Item(D(2026, 10, 20), "UBER *TRIP", category: "Serviços"));

        // Act
        var result = await Build(analysis);

        // Assert — vale a escolha mais recente do usuário
        Assert.Equal("cat-transport", Assert.Single(result.Items).CategoryId);
    }

    [Fact]
    public async Task BuildReviewAsync_WithHistoryPointingToDeletedCategory_ShouldFallBackToAiHint()
    {
        // Arrange
        _categories.GetByUserIdAsync(UserId).Returns(
        [
            new Category { Id = "cat-old", UserId = UserId, Name = "Antiga", Type = CategoryType.Expense, IsDeleted = true },
            new Category { Id = "cat-food", UserId = UserId, Name = "Alimentação", Type = CategoryType.Expense }
        ]);
        _transactions.GetByUserAsync(UserId).Returns(
        [
            new CreditCardTransaction { UserId = UserId, Description = "PADARIA", CategoryId = "cat-old", PurchaseDate = new DateTime(2026, 9, 1) },
            new CreditCardTransaction { UserId = UserId, Description = "PADARIA", CategoryId = "cat-x", PurchaseDate = new DateTime(2026, 9, 2), IsDeleted = true }
        ]);
        var analysis = StandardAnalysis(Item(D(2026, 10, 20), "PADARIA", category: "Alimentação"));

        // Act
        var result = await Build(analysis);

        // Assert
        Assert.Equal("cat-food", Assert.Single(result.Items).CategoryId);
    }

    [Fact]
    public async Task BuildReviewAsync_WithoutCategories_ShouldKeepHintAndLeaveCategoryEmpty()
    {
        // Arrange
        var analysis = StandardAnalysis(Item(D(2026, 10, 20), "PADARIA", category: "Alimentação"));

        // Act
        var result = await Build(analysis);

        // Assert
        var item = Assert.Single(result.Items);
        Assert.Null(item.CategoryId);
        Assert.Equal("Alimentação", item.CategoryHint);
    }

    // --- Coerência entre fechamento e vencimento (dia e mês invertidos na leitura) ---

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BuildReviewAsync_WithClosingDayAndMonthSwapped_ShouldCorrectAndInform(bool yearPrinted)
    {
        // Arrange — fatura fecha 08/11 e vence 15/11, mas o fechamento foi lido como 11/08
        var card = new CreditCard { Id = "card-1", UserId = UserId, ClosingDay = 8, BillingDueDay = 15 };
        var analysis = yearPrinted
            ? Analysis(D(2026, 8, 11), D(2026, 11, 15), Item(D(2026, 11, 3)))
            : Analysis(NoYear(8, 11), NoYear(11, 15), Item(NoYear(11, 3)));

        // Act
        var result = await Build(analysis, card: card);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal("2026-11", result.ReferenceMonth);
        Assert.Equal(new DateTime(2026, 11, 8), result.Invoice!.ClosingDate);
        Assert.Equal(new DateTime(2026, 11, 15), result.Invoice.DueDate);
        var warning = Assert.Single(result.Warnings);
        Assert.Equal(InvoiceImportWarningCode.DocumentDateCorrected, warning.Code);
        Assert.False(warning.IsBlocking);
        Assert.Contains("fechamento de 11/08/2026 para 08/11/2026", warning.Message);
    }

    [Fact]
    public async Task BuildReviewAsync_WithDueDayAndMonthSwapped_ShouldCorrectDue()
    {
        // Arrange — vence 10/11, lido como 11/10 (antes do fechamento de 02/11)
        var analysis = Analysis(D(2026, 11, 2), D(2026, 10, 11), Item(D(2026, 10, 20)));

        // Act
        var result = await Build(analysis);

        // Assert
        Assert.Equal(new DateTime(2026, 11, 2), result.Invoice!.ClosingDate);
        Assert.Equal(new DateTime(2026, 11, 10), result.Invoice.DueDate);
        var warning = Assert.Single(result.Warnings);
        Assert.Equal(InvoiceImportWarningCode.DocumentDateCorrected, warning.Code);
        Assert.Contains("vencimento de 11/10/2026 para 10/11/2026", warning.Message);
    }

    [Fact]
    public async Task BuildReviewAsync_WithIncoherentDatesThatCannotBeSwapped_ShouldKeepThemAndBlock()
    {
        // Arrange — dias acima de 12 não admitem troca; fechamento em agosto e vencimento em novembro
        var analysis = Analysis(D(2026, 8, 20), D(2026, 11, 15), Item(D(2026, 8, 10)));

        // Act
        var result = await Build(analysis);

        // Assert
        Assert.DoesNotContain(result.Warnings, w => w.Code == InvoiceImportWarningCode.DocumentDateCorrected);
        Assert.Equal(new DateTime(2026, 8, 20), result.Invoice!.ClosingDate);
        var due = Assert.Single(result.Warnings, w => w.Code == InvoiceImportWarningCode.DueDayMismatch);
        Assert.True(due.IsBlocking);
        Assert.Contains("15/11/2026", due.Message);
        Assert.Contains("seria 10/09/2026", due.Message);
    }

    [Fact]
    public async Task BuildReviewAsync_WithClosingPostponedToNextMonth_ShouldKeepReferenceMonthAndOnlyInform()
    {
        // Arrange — cartão fecha dia 30; em 2026-10-31 (sáb) → banco fechou 02/11
        var card = new CreditCard { Id = "card-1", UserId = UserId, ClosingDay = 31, BillingDueDay = 8 };
        var analysis = Analysis(D(2026, 11, 2), null, Item(D(2026, 10, 20)));

        // Act
        var result = await Build(analysis, card: card);

        // Assert
        Assert.Equal("2026-10", result.ReferenceMonth);
        var warning = Assert.Single(result.Warnings);
        Assert.False(warning.IsBlocking);
    }

    [Fact]
    public async Task BuildReviewAsync_WithDay31CardInShortMonth_ShouldNotWarn()
    {
        // Arrange — cartão fecha dia 31; em fevereiro o fechamento cai no dia 28
        var card = new CreditCard { Id = "card-1", UserId = UserId, ClosingDay = 31, BillingDueDay = 10 };
        var analysis = Analysis(D(2026, 2, 28), D(2026, 3, 10), Item(D(2026, 2, 20)));

        // Act
        var result = await Build(analysis, today: new DateOnly(2026, 3, 1), card: card);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal("2026-02", result.ReferenceMonth);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public void CheckCardSchedule_AfterCardAdjustment_ShouldNoLongerBlock()
    {
        // Arrange — revalidação na confirmação contra o cadastro atual
        var invoice = new InvoiceImportDocumentInfo
        {
            ClosingDate = new DateTime(2026, 11, 8),
            ReferenceMonth = "2026-11",
            DueDate = new DateTime(2026, 11, 15)
        };
        var wrongCard = new CreditCard { ClosingDay = 2, BillingDueDay = 10 };
        var adjustedCard = new CreditCard { ClosingDay = 8, BillingDueDay = 15 };

        // Act
        var before = _service.CheckCardSchedule(invoice, wrongCard);
        var after = _service.CheckCardSchedule(invoice, adjustedCard);

        // Assert
        Assert.Equal(2, before.Count(w => w.IsBlocking));
        Assert.Empty(after);
    }

    [Fact]
    public void CheckCardSchedule_WithCalculatedClosing_ShouldSkipClosingComparison()
    {
        // Arrange
        var invoice = new InvoiceImportDocumentInfo
        {
            ClosingDate = new DateTime(2026, 11, 2),
            ClosingDateCalculated = true,
            ReferenceMonth = "2026-11"
        };

        // Act
        var warnings = _service.CheckCardSchedule(invoice, new CreditCard { ClosingDay = 20, BillingDueDay = 28 });

        // Assert
        Assert.Empty(warnings);
    }

    // --- Titulares ---

    [Fact]
    public async Task BuildReviewAsync_WithSeveralHolders_ShouldGroupByNormalizedNameAndPrefix()
    {
        // Arrange — nome cortado em 20 caracteres e com/sem acento
        var analysis = StandardAnalysis(
            Item(D(2026, 10, 20), amount: 100m, holder: "JOÃO DA SILVA SANTOS", holderType: InvoiceImportHolderType.Primary, card: "6720"),
            Item(D(2026, 10, 21), amount: 50m, holder: "Joao da Silva Santos Filho", holderType: InvoiceImportHolderType.Primary, card: "1111"),
            Item(D(2026, 10, 22), amount: 30m, holder: "joao  da silva santos", type: CreditCardTransactionType.Refund, card: "6720"),
            Item(D(2026, 10, 23), amount: 70m, holder: "MARIA DA SILVA", holderType: InvoiceImportHolderType.Additional, card: "2222"));

        // Act
        var result = await Build(analysis);

        // Assert
        Assert.Equal(2, result.Holders.Count);
        var joao = result.Holders.Single(h => h.Name == "Joao da Silva Santos Filho");
        Assert.Equal(InvoiceImportHolderType.Primary, joao.Type);
        Assert.Equal(3, joao.ItemCount);
        Assert.Equal(120m, joao.TotalAmount); // 100 + 50 − 30 (estorno)
        Assert.Equal(["1111", "6720"], joao.CardLastDigits);
        var maria = result.Holders.Single(h => h.Name == "MARIA DA SILVA");
        Assert.Equal(InvoiceImportHolderType.Additional, maria.Type);
        Assert.Equal(1, maria.ItemCount);
        // Itens padronizados com o nome do grupo
        Assert.Equal(3, result.Items.Count(i => i.HolderName == "Joao da Silva Santos Filho"));
    }

    [Fact]
    public async Task BuildReviewAsync_WithSections_ShouldSumPrintedSubtotalsPerHolderIncludingTruncatedNames()
    {
        // Arrange — caso Itaú: titular com bloco nacional (nome completo) e internacional (nome cortado + IOF)
        const string full = "YOLANDA SARABELLA NUNES FRANCA";
        const string cut = "YOLANDA SARABELLA NU";
        var iof = Item(null, "Repasse de IOF", 1.75m, holder: cut) with { DatedAtClosing = true };
        var analysis = StandardAnalysis(
            Item(D(2026, 10, 20), "MERCADO", 100m, holder: full, holderType: InvoiceImportHolderType.Primary),
            Item(D(2026, 10, 21), "BOOKING", 50m, holder: cut),
            iof,
            Item(D(2026, 10, 20), "RAPPI", 1.12m, holder: "LUAN FAUTH"),
            Item(D(2026, 10, 20), "CANCELAMENTO DE COMPRA", 1.12m, holder: "LUAN FAUTH", type: CreditCardTransactionType.Refund),
            Item(D(2026, 10, 22), "LOJA", 200m, holder: "LUAN FAUTH")) with
        {
            Sections =
            [
                new InvoiceDocumentSectionDto(full, InvoiceImportHolderType.Primary, "d", 100m, 1),
                new InvoiceDocumentSectionDto(cut, InvoiceImportHolderType.Primary, "i", 51.75m, 2),
                new InvoiceDocumentSectionDto("LUAN FAUTH", InvoiceImportHolderType.Additional, "d", 200m, 3)
            ]
        };

        // Act
        var result = await Build(analysis);

        // Assert
        var yolanda = result.Holders.Single(h => h.Name == full);
        Assert.Equal(151.75m, yolanda.PrintedTotalAmount);
        Assert.Equal(151.75m, yolanda.TotalAmount);
        var luan = result.Holders.Single(h => h.Name == "LUAN FAUTH");
        Assert.Equal(200m, luan.PrintedTotalAmount);
        Assert.Equal(200m, luan.TotalAmount); // estorno soma negativo

        // Repasse de IOF recebe a data de fechamento, sem alerta de data ausente
        var iofItem = result.Items.Single(i => i.Description == "Repasse de IOF");
        Assert.Equal(new DateTime(2026, 11, 2), iofItem.Date);
        Assert.Empty(iofItem.Warnings);
        Assert.True(iofItem.IsSelectedByDefault);
    }

    [Fact]
    public async Task BuildReviewAsync_WhenAHolderSectionHasNoSubtotal_ShouldLeavePrintedTotalNull()
    {
        // Arrange
        var analysis = StandardAnalysis(
            Item(D(2026, 10, 20), "A", 10m, holder: "ANA"),
            Item(D(2026, 10, 20), "B", 20m, holder: "ANA"),
            Item(D(2026, 10, 20), "C", 30m, holder: "BRUNO"),
            Item(D(2026, 10, 20), "D", 40m)) with
        {
            Sections =
            [
                new InvoiceDocumentSectionDto("ANA", InvoiceImportHolderType.Unknown, "d", 10m, 1),
                new InvoiceDocumentSectionDto("ANA", InvoiceImportHolderType.Unknown, "i", null, 1)
            ]
        };

        // Act
        var result = await Build(analysis);

        // Assert — soma parcial não serve de conferência; titular sem bloco e grupo sem titular ficam sem subtotal
        Assert.All(result.Holders, h => Assert.Null(h.PrintedTotalAmount));
    }

    [Fact]
    public async Task BuildReviewAsync_WithPeriodTotal_ShouldKeepItBesideStatementTotal()
    {
        // Arrange
        var analysis = StandardAnalysis(Item(D(2026, 10, 20))) with
        {
            Invoice = new InvoiceDocumentInfoDto("Itaú", null, D(2026, 11, 2), D(2026, 11, 10), 24872.94m, false, 24833.95m)
        };

        // Act
        var result = await Build(analysis);

        // Assert
        Assert.Equal(24872.94m, result.Invoice!.TotalAmount);
        Assert.Equal(24833.95m, result.Invoice.PeriodTotalAmount);
        Assert.Null(result.Holders.SingleOrDefault()?.PrintedTotalAmount);
    }

    [Fact]
    public async Task BuildReviewAsync_WithoutHolderInformation_ShouldUseImplicitHolder()
    {
        // Act
        var result = await Build(StandardAnalysis(Item(D(2026, 10, 20)), Item(D(2026, 10, 21))));

        // Assert
        Assert.Empty(result.Holders);
        Assert.All(result.Items, i => Assert.Null(i.HolderName));
    }

    [Fact]
    public async Task BuildReviewAsync_WithSomeItemsWithoutHolder_ShouldGroupThemAsUnidentified()
    {
        // Act
        var result = await Build(StandardAnalysis(Item(D(2026, 10, 20), holder: "ANA"), Item(D(2026, 10, 21))));

        // Assert
        Assert.Equal(2, result.Holders.Count);
        var unidentified = result.Holders.Single(h => h.Name == InvoiceImportReviewService.UnidentifiedHolderName);
        Assert.Equal(1, unidentified.ItemCount);
        Assert.False(unidentified.IsSuggested);
    }

    [Fact]
    public async Task BuildReviewAsync_ShouldPreferHoldersFromLastConfirmedImport()
    {
        // Arrange
        _imports.GetLastConfirmedByCardAsync(UserId, "card-1")
            .Returns(new CreditCardInvoiceImport { SelectedHolders = ["MARIA DA SILVA"] });
        _users.GetByIdAsync(UserId).Returns(new User { Id = UserId, FullName = "João da Silva" });
        var analysis = StandardAnalysis(
            Item(D(2026, 10, 20), holder: "JOAO DA SILVA"),
            Item(D(2026, 10, 21), holder: "MARIA DA SILVA"));

        // Act
        var result = await Build(analysis);

        // Assert
        Assert.True(result.Holders.Single(h => h.Name == "MARIA DA SILVA").IsSuggested);
        Assert.False(result.Holders.Single(h => h.Name == "JOAO DA SILVA").IsSuggested);
    }

    [Fact]
    public async Task BuildReviewAsync_WithoutPreviousImport_ShouldSuggestHolderMatchingUserFullName()
    {
        // Arrange — nome cortado pelo banco é prefixo do nome completo do usuário
        _users.GetByIdAsync(UserId).Returns(new User { Id = UserId, Name = "Jo", FullName = "João da Silva Santos Pereira" });
        var analysis = StandardAnalysis(
            Item(D(2026, 10, 20), holder: "JOAO DA SILVA SANTOS"),
            Item(D(2026, 10, 21), holder: "MARIA DA SILVA"));

        // Act
        var result = await Build(analysis);

        // Assert
        Assert.True(result.Holders.Single(h => h.Name == "JOAO DA SILVA SANTOS").IsSuggested);
        Assert.False(result.Holders.Single(h => h.Name == "MARIA DA SILVA").IsSuggested);
    }

    [Fact]
    public void ApplyHolderSuggestion_WithEmptyFullName_ShouldUseUserName()
    {
        // Arrange — o serviço passa Name quando FullName está vazio
        var holders = new List<InvoiceImportHolder> { new() { Name = "ANA" }, new() { Name = "CARLOS" } };

        // Act
        InvoiceImportReviewService.ApplyHolderSuggestion(holders, [], "Carlos");

        // Assert
        Assert.False(holders[0].IsSuggested);
        Assert.True(holders[1].IsSuggested);
    }

    [Fact]
    public async Task BuildReviewAsync_WithSingleHolderNotMatchingUser_ShouldSuggestIt()
    {
        // Act
        var result = await Build(StandardAnalysis(Item(D(2026, 10, 20), holder: "FULANO")));

        // Assert
        Assert.True(Assert.Single(result.Holders).IsSuggested);
    }

    [Fact]
    public void ApplyHolderSuggestion_WithSeveralUnmatchedHolders_ShouldSuggestNone()
    {
        // Arrange
        var holders = new List<InvoiceImportHolder> { new() { Name = "ANA" }, new() { Name = "BRUNO" } };

        // Act
        InvoiceImportReviewService.ApplyHolderSuggestion(holders, ["PEDRO"], "Carla");

        // Assert
        Assert.All(holders, h => Assert.False(h.IsSuggested));
    }
    // --- Duplicidade (Tarefa 4) ---

    [Fact]
    public async Task BuildReviewAsync_WhenInvoiceWasAlreadyImported_ShouldAddGeneralWarningWithDate()
    {
        // Arrange
        _imports.GetLastConfirmedByCardAsync(UserId, "card-1", "2026-11")
            .Returns(new CreditCardInvoiceImport { ConfirmedAt = new DateTime(2026, 11, 5, 15, 0, 0, DateTimeKind.Utc) });

        // Act
        var result = await Build(StandardAnalysis(Item(D(2026, 10, 20))));

        // Assert
        var warning = Assert.Single(result.Warnings);
        Assert.Equal(InvoiceImportWarningCode.InvoiceAlreadyImported, warning.Code);
        Assert.Contains("05/11", warning.Message);
        Assert.False(warning.IsBlocking);
        Assert.NotNull(result.Items[0].Fingerprint);
    }

    [Fact]
    public async Task BuildReviewAsync_ShouldDetectDuplicatesOnlyForSuggestedHolders()
    {
        // Arrange — usuário é o João; a compra da Maria vem antes e não pode consumir a transação existente
        _users.GetByIdAsync(UserId).Returns(new User { Id = UserId, FullName = "Joao da Silva" });
        _transactions.GetByCardAsync(UserId, "card-1").Returns([
            new CreditCardTransaction { UserId = UserId, CreditCardId = "card-1", PurchaseDate = new DateTime(2026, 10, 20),
                TotalAmount = 5m, InstallmentAmount = 5m, InstallmentNumber = 1, TotalInstallments = 1, Description = "CAFE" }
        ]);
        var analysis = StandardAnalysis(
            Item(D(2026, 10, 20), "CAFE", 5m, holder: "MARIA DA SILVA"),
            Item(D(2026, 10, 20), "CAFE", 5m, holder: "JOAO DA SILVA"));

        // Act
        var result = await Build(analysis);

        // Assert
        Assert.Empty(result.Items[0].Warnings);
        Assert.Equal([InvoiceImportWarningCode.PossibleDuplicate], result.Items[1].Warnings);
        Assert.False(result.Items[1].IsSelectedByDefault);
    }

    [Fact]
    public async Task BuildReviewAsync_WithOverlappingScreenshots_ShouldMergeBeforeGroupingHolders()
    {
        // Arrange
        InvoiceDocumentItemDto FromFile(int file) =>
            Item(D(2026, 10, 20), "PADARIA", 12m, holder: "ANA") with { Source = new InvoiceDocumentSourceDto(file, null, null, null) };

        // Act
        var result = await Build(StandardAnalysis(FromFile(0), FromFile(1)));

        // Assert
        Assert.Single(result.Items);
        Assert.Equal(1, Assert.Single(result.Holders).ItemCount);
    }

    // --- Conferência com a planilha (anti-alucinação) ---

    private static SpreadsheetContent Sheet(bool truncated = false) => new(
    [
        new SpreadsheetSheet("Fatura",
        [
            new SpreadsheetRow(7, ["2026-10-20", "MERCADO BOM", "", "150.5"]),
            new SpreadsheetRow(8, ["21/10", "PADARIA", "R$ 1.234,56"]),
            new SpreadsheetRow(9, ["ESTORNO LOJA", "-30"])
        ])
    ], truncated);

    private static InvoiceDocumentItemDto FromRow(InvoiceDocumentItemDto item, string? sheet, int? row) =>
        item with { Source = new InvoiceDocumentSourceDto(null, null, sheet, row) };

    [Fact]
    public async Task BuildReviewAsync_WithSpreadsheet_ShouldAcceptItemsMatchingTheirRow()
    {
        // Arrange
        var analysis = StandardAnalysis(
            FromRow(Item(D(2026, 10, 20), "MERCADO BOM", 150.5m), "Fatura", 7),
            FromRow(Item(NoYear(10, 21), "PADARIA", 1234.56m), "fatura", 8),
            FromRow(Item(D(2026, 10, 22), "ESTORNO LOJA", 30m, type: CreditCardTransactionType.Refund), null, 9));

        // Act
        var result = await _service.BuildReviewAsync(UserId, _card, analysis, Today, Sheet());

        // Assert
        Assert.All(result.Items, i => Assert.DoesNotContain(InvoiceImportWarningCode.NotFoundInSpreadsheet, i.Warnings));
        Assert.DoesNotContain(result.Warnings, w => w.Code == InvoiceImportWarningCode.CellTruncated);
    }

    [Theory]
    [InlineData(7, 999.99, 20)]  // valor inventado
    [InlineData(7, 150.5, 19)]   // data diferente da linha
    [InlineData(42, 150.5, 20)]  // linha inexistente
    [InlineData(null, 150.5, 20)] // sem referência de linha
    public async Task BuildReviewAsync_WithItemNotInItsRow_ShouldFlagBlockingNotFound(int? row, double amount, int day)
    {
        // Arrange
        var analysis = StandardAnalysis(FromRow(Item(D(2026, 10, day), "MERCADO BOM", (decimal)amount), "Fatura", row));

        // Act
        var result = await _service.BuildReviewAsync(UserId, _card, analysis, Today, Sheet());

        // Assert
        var item = Assert.Single(result.Items);
        Assert.Contains(InvoiceImportWarningCode.NotFoundInSpreadsheet, item.Warnings);
        Assert.True(InvoiceImportReviewService.IsBlocking(InvoiceImportWarningCode.NotFoundInSpreadsheet));
        Assert.False(item.IsSelectedByDefault);
    }

    [Fact]
    public async Task BuildReviewAsync_WithUnknownSheet_ShouldFlagNotFound()
    {
        // Arrange
        var analysis = StandardAnalysis(FromRow(Item(D(2026, 10, 20), "MERCADO BOM", 150.5m), "Outra aba", 7));

        // Act
        var result = await _service.BuildReviewAsync(UserId, _card, analysis, Today, Sheet());

        // Assert
        Assert.Contains(InvoiceImportWarningCode.NotFoundInSpreadsheet, Assert.Single(result.Items).Warnings);
    }

    [Fact]
    public async Task BuildReviewAsync_WithTruncatedCells_ShouldAddInformativeWarning()
    {
        // Arrange
        var analysis = StandardAnalysis(FromRow(Item(D(2026, 10, 20), "MERCADO BOM", 150.5m), "Fatura", 7));

        // Act
        var result = await _service.BuildReviewAsync(UserId, _card, analysis, Today, Sheet(truncated: true));

        // Assert
        var warning = Assert.Single(result.Warnings, w => w.Code == InvoiceImportWarningCode.CellTruncated);
        Assert.False(warning.IsBlocking);
    }

    [Fact]
    public async Task BuildReviewAsync_WithoutSpreadsheet_ShouldNotCheckRows()
    {
        // Arrange: PDF/imagens não têm texto de origem exato
        var analysis = StandardAnalysis(Item(D(2026, 10, 20), "MERCADO BOM", 150.5m));

        // Act
        var result = await Build(analysis);

        // Assert
        Assert.DoesNotContain(InvoiceImportWarningCode.NotFoundInSpreadsheet, Assert.Single(result.Items).Warnings);
    }

    [Theory]
    [InlineData("150.5", 150.5)]
    [InlineData("-1234.56", -1234.56)]
    [InlineData("R$ 1.234,56", 1234.56)]
    [InlineData("-R$ 12,00", -12)]
    [InlineData("1,234.56", 1234.56)]
    public void TryParseSpreadsheetAmount_ShouldReadInvariantAndBrazilianFormats(string cell, double expected)
    {
        // Act & Assert
        Assert.True(InvoiceImportReviewService.TryParseSpreadsheetAmount(cell, out var value));
        Assert.Equal((decimal)expected, value);
    }

    [Theory]
    [InlineData("2026-10-20")]
    [InlineData("21/10")]
    [InlineData("MERCADO")]
    [InlineData("")]
    public void TryParseSpreadsheetAmount_ShouldRejectDatesAndText(string cell)
    {
        // Act & Assert
        Assert.False(InvoiceImportReviewService.TryParseSpreadsheetAmount(cell, out _));
    }

    // --- OFX (fatura convertida, sem IA) ---

    private static OfxStatementTransaction OfxTx(int year, int month, int day, decimal amount, string description) =>
        new(new DateTime(year, month, day, 0, 0, 0, DateTimeKind.Utc), amount, description, null, amount < 0 ? "DEBIT" : "CREDIT");

    private static InvoiceDocumentAnalysisResultDto Ofx(params OfxStatementTransaction[] transactions) =>
        InvoiceImportOfxConverter.Convert(new OfxCreditCardStatement("NU PAGAMENTOS S.A.", null, null, transactions));

    [Fact]
    public async Task BuildReviewAsync_Ofx_ShouldUseLatestItemForReferenceMonthAndAddHolderNote()
    {
        // Arrange — cartão fecha dia 2; hoje é 09/11/2026
        var analysis = Ofx(
            OfxTx(2026, 10, 5, -50m, "Padaria"),
            OfxTx(2026, 10, 28, -30m, "Farmácia"),
            OfxTx(2026, 11, 1, -20m, "Mercado"));

        // Act
        var result = await Build(analysis);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal("2026-11", result.ReferenceMonth);
        Assert.Equal(new DateTime(2026, 11, 2), result.Invoice!.ClosingDate);
        Assert.True(result.Invoice.ClosingDateCalculated);
        Assert.Equal("NU PAGAMENTOS S.A.", result.Invoice.Issuer);
        Assert.Contains(result.Warnings, w => w.Code == InvoiceImportWarningCode.ClosingDateCalculated);
        var holderNote = Assert.Single(result.Warnings, w => w.Code == InvoiceImportWarningCode.HolderNotInformed);
        Assert.False(holderNote.IsBlocking);
        Assert.Equal(InvoiceImportReviewService.HolderNotInformedMessage, holderNote.Message);
        Assert.DoesNotContain(result.Warnings, w => w.Code == InvoiceImportWarningCode.InvoiceNotClosed);
        Assert.Empty(result.Holders); // titular único implícito, sem escolha
        Assert.Equal(3, result.Items.Count);
        Assert.All(result.Items, i => Assert.True(i.IsSelectedByDefault));
    }

    [Fact]
    public async Task BuildReviewAsync_OfxWithPurchaseOnClosingDay_ShouldKeepItInThatInvoice()
    {
        // Arrange — compra no próprio dia do fechamento (dia 2) fica na fatura que fecha nesse dia
        var analysis = Ofx(OfxTx(2026, 10, 20, -50m, "Padaria"), OfxTx(2026, 11, 2, -20m, "Mercado"));

        // Act
        var result = await Build(analysis);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal("2026-11", result.ReferenceMonth);
        Assert.Equal(new DateTime(2026, 11, 2), result.Invoice!.ClosingDate);
        Assert.All(result.Items, i => Assert.DoesNotContain(InvoiceImportWarningCode.FutureDate, i.Warnings));
    }

    [Fact]
    public async Task BuildReviewAsync_OfxWithFutureClosing_ShouldSucceedWithNotClosedWarning()
    {
        // Arrange — compra de 05/11 já é da fatura que fecha em 02/12, depois de hoje (09/11)
        var analysis = Ofx(OfxTx(2026, 11, 5, -50m, "Padaria"));

        // Act
        var result = await Build(analysis);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal("2026-12", result.ReferenceMonth);
        Assert.Equal(new DateTime(2026, 12, 2), result.Invoice!.ClosingDate);
        var warning = Assert.Single(result.Warnings, w => w.Code == InvoiceImportWarningCode.InvoiceNotClosed);
        Assert.False(warning.IsBlocking);
        Assert.Contains("02/12", warning.Message);
        var item = Assert.Single(result.Items);
        Assert.Empty(item.Warnings);
        Assert.True(item.IsSelectedByDefault);
    }

    [Fact]
    public async Task BuildReviewAsync_OfxWithItemAfterToday_ShouldBlockOnlyThatItem()
    {
        // Arrange
        var analysis = Ofx(OfxTx(2026, 11, 5, -50m, "Padaria"), OfxTx(2026, 11, 10, -20m, "Mercado"));

        // Act
        var result = await Build(analysis);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Empty(result.Items[0].Warnings);
        Assert.Contains(InvoiceImportWarningCode.FutureDate, result.Items[1].Warnings);
        Assert.False(result.Items[1].IsSelectedByDefault);
    }

    [Fact]
    public async Task BuildReviewAsync_NonOfxWithFutureCalculatedClosing_ShouldStillFail()
    {
        // Arrange — mesmos itens do caso OFX, mas vindos da IA (sem fechamento nem vencimento no documento)
        var analysis = Ofx(OfxTx(2026, 11, 5, -50m, "Padaria")) with { IsOfx = false };

        // Act
        var result = await Build(analysis);

        // Assert
        Assert.False(result.IsSuccess);
        Assert.Equal(InvoiceImportReviewService.NotClosedMessage, result.FailureMessage);
    }

    [Fact]
    public async Task BuildReviewAsync_NonOfx_ShouldNotAddHolderNote()
    {
        // Act
        var result = await Build(StandardAnalysis(Item(D(2026, 10, 20))));

        // Assert
        Assert.DoesNotContain(result.Warnings, w => w.Code == InvoiceImportWarningCode.HolderNotInformed);
    }

    [Fact]
    public async Task BuildReviewAsync_OfxInstallmentNotRegistered_ShouldBeDeselected()
    {
        // Arrange — parcela 9/10 datada no início do período, sem o parcelamento cadastrado
        var analysis = Ofx(OfxTx(2026, 10, 3, -120.50m, "Pg *Anhanguera Educaci - Parcela 9/10"));

        // Act
        var result = await Build(analysis);

        // Assert
        var item = Assert.Single(result.Items);
        Assert.Equal("Pg *Anhanguera Educaci", item.Description);
        Assert.Equal(9, item.InstallmentNumber);
        Assert.Equal(10, item.TotalInstallments);
        Assert.Contains(InvoiceImportWarningCode.PreviousInstallmentsNotRegistered, item.Warnings);
        Assert.False(item.IsSelectedByDefault);
    }

    [Fact]
    public async Task BuildReviewAsync_Ofx_ShouldSuggestCategoryFromPurchaseHistory()
    {
        // Arrange
        var expense = new Category { Id = "cat-food", UserId = UserId, Name = "Alimentação", Type = CategoryType.Expense };
        _categories.GetByUserIdAsync(UserId).Returns([expense]);
        _transactions.GetByUserAsync(UserId).Returns([
            new CreditCardTransaction
            {
                Id = "t1", UserId = UserId, CreditCardId = "card-9", Description = "PADARIA SÃO JOÃO",
                CategoryId = "cat-food", PurchaseDate = new DateTime(2026, 9, 10)
            }
        ]);
        var analysis = Ofx(OfxTx(2026, 10, 20, -15m, "Padaria São João"), OfxTx(2026, 10, 21, -40m, "Loja Nova"));

        // Act
        var result = await Build(analysis);

        // Assert
        Assert.Equal("cat-food", result.Items[0].CategoryId);
        Assert.Null(result.Items[1].CategoryId);
    }
}
