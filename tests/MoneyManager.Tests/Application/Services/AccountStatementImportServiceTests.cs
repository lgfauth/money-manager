using Microsoft.Extensions.Logging;
using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.Services;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Exceptions;
using MoneyManager.Domain.Interfaces;
using MoneyManager.Tests.Application.Validators;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace MoneyManager.Tests.Application.Services;

public class AccountStatementImportServiceTests
{
    private const string UserId = "user-1";
    private const string AccountId = "64b7f0c2a1b2c3d4e5f60718";
    private const string ImportId = "64b7f0c2a1b2c3d4e5f60799";

    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly IRepository<Account> _accounts = Substitute.For<IRepository<Account>>();
    private readonly IRepository<Category> _categories = Substitute.For<IRepository<Category>>();
    private readonly ITransactionRepository _transactions = Substitute.For<ITransactionRepository>();
    private readonly IAccountStatementImportRepository _imports = Substitute.For<IAccountStatementImportRepository>();
    private readonly IAccountStatementImportFileRepository _files = Substitute.For<IAccountStatementImportFileRepository>();
    private readonly IAccountStatementImportEligibilityService _eligibility = Substitute.For<IAccountStatementImportEligibilityService>();
    private readonly IOfxStatementReader _reader = Substitute.For<IOfxStatementReader>();
    private readonly IImageNormalizationService _imageNormalization = Substitute.For<IImageNormalizationService>();
    private readonly ISpreadsheetTextExtractor _spreadsheetExtractor = Substitute.For<ISpreadsheetTextExtractor>();
    // 03/12/2026 12h em Brasília
    private readonly FixedTimeProvider _time = new(new DateTimeOffset(2026, 12, 3, 15, 0, 0, TimeSpan.Zero));
    private readonly AccountStatementImportService _service;

    private readonly Account _account = new() { Id = AccountId, UserId = UserId, Name = "Nubank", Type = AccountType.Checking, Balance = 1000m };
    private readonly List<Transaction> _inPeriod = [];
    private readonly List<Transaction> _afterStatementDate = [];
    private readonly List<Transaction> _history = [];
    private readonly List<Category> _userCategories = [];

    public AccountStatementImportServiceTests()
    {
        _unitOfWork.Accounts.Returns(_accounts);
        _unitOfWork.Categories.Returns(_categories);
        _unitOfWork.Transactions.Returns(_transactions);
        _unitOfWork.AccountStatementImports.Returns(_imports);
        _unitOfWork.AccountStatementImportFiles.Returns(_files);

        _accounts.GetByIdAsync(AccountId).Returns(_account);
        _categories.GetByUserIdAsync(UserId).Returns(_ => _userCategories);
        _imports.AddAsync(Arg.Any<AccountStatementImport>()).Returns(ci => ci.Arg<AccountStatementImport>());
        _imports.GetConfirmedOverlappingAsync(UserId, AccountId, Arg.Any<DateTime>(), Arg.Any<DateTime>())
            .Returns(Array.Empty<AccountStatementImport>());
        // Candidatas da comparação (com data final) e transações posteriores ao saldo do extrato (sem data final)
        _transactions.GetByAccountInPeriodAsync(UserId, AccountId, Arg.Any<DateTime>(), Arg.Is<DateTime?>(d => d != null))
            .Returns(_ => _inPeriod);
        _transactions.GetByAccountInPeriodAsync(UserId, AccountId, Arg.Any<DateTime>(), Arg.Is<DateTime?>(d => d == null))
            .Returns(_ => _afterStatementDate);
        _transactions.GetByImportFingerprintsAsync(UserId, AccountId, Arg.Any<IEnumerable<string>>())
            .Returns(Array.Empty<Transaction>());
        _transactions.GetByUserFromDateAsync(UserId, Arg.Any<DateTime>()).Returns(_ => _history);

        // Regras e comparação reais: o service entrega o job já classificado
        var review = new StatementImportReviewService(_unitOfWork);
        _service = new AccountStatementImportService(
            _unitOfWork, _eligibility, review, _reader, _imageNormalization, _spreadsheetExtractor,
            Substitute.For<ITransactionService>(), _time,
            Substitute.For<ILogger<AccountStatementImportService>>());
    }

    private static DateTime Date(int month, int day) => new(2026, month, day, 0, 0, 0, DateTimeKind.Utc);

    private static CreateStatementImportRequestDto Request(string accountId = AccountId) =>
        new() { AccountId = accountId, Files = [CreateStatementImportValidatorTests.Ofx()] };

    private static OfxStatement Statement(params OfxStatementTransaction[] transactions) => new(
        BankName: "Banco Exemplo",
        BankId: "0260",
        BranchId: "0001",
        AccountId: "12345-6",
        AccountType: "CHECKING",
        PeriodStart: Date(11, 1),
        PeriodEnd: Date(11, 30),
        LedgerBalance: 940m,
        LedgerBalanceDate: Date(11, 30),
        Transactions: transactions);

    private void ReaderReturns(params OfxStatementTransaction[] transactions) =>
        _reader.Read(Arg.Any<byte[]>()).Returns(Statement(transactions));

    private async Task AssertNothingCreatedAsync()
    {
        await _imports.DidNotReceive().AddAsync(Arg.Any<AccountStatementImport>());
        await _files.DidNotReceive().AddManyAsync(Arg.Any<IEnumerable<AccountStatementImportFile>>());
    }

    // --- CreateAsync ---

    [Fact]
    public async Task CreateAsync_WithValidOfx_ShouldSaveJobAwaitingReviewWithClassifiedItemsAndNoFile()
    {
        // Arrange
        ReaderReturns(
            new OfxStatementTransaction(Date(11, 20), -50m, "PADARIA CENTRAL", "fit-1", "DEBIT"),
            new OfxStatementTransaction(Date(11, 25), 1000m, "SALARIO EMPRESA", "fit-2", "CREDIT"),
            new OfxStatementTransaction(Date(11, 26), -10m, "MERCADO BOM PRECO", "fit-3", "DEBIT"));
        _inPeriod.Add(new Transaction
        {
            Id = "tx-1", UserId = UserId, AccountId = AccountId, Type = TransactionType.Expense,
            Amount = 10m, Date = Date(11, 26), Description = "Mercado Bom Preço"
        });
        AccountStatementImport? saved = null;
        await _imports.AddAsync(Arg.Do<AccountStatementImport>(j => saved = j));

        // Act
        var result = await _service.CreateAsync(UserId, Request());

        // Assert
        Assert.NotNull(saved);
        Assert.Equal(UserId, saved!.UserId);
        Assert.Equal(AccountId, saved.AccountId);
        Assert.Equal(StatementImportStatus.AwaitingReview, saved.Status);
        Assert.Equal(StatementImportSourceType.Ofx, saved.SourceType);
        Assert.Equal(1, saved.FileCount);
        Assert.NotNull(saved.ProcessedAt);
        Assert.Equal("Banco Exemplo", saved.Statement!.BankName);
        Assert.Equal("0001", saved.Statement.Agency);
        Assert.Equal("12345-6", saved.Statement.AccountNumber);
        Assert.Equal(940m, saved.Statement.ClosingBalance);
        Assert.Equal(Date(11, 30), saved.Statement.ClosingBalanceDate);

        Assert.Equal([50m, 1000m, 10m], saved.Items.Select(i => i.Amount));
        Assert.Equal([TransactionType.Expense, TransactionType.Income, TransactionType.Expense], saved.Items.Select(i => i.Type));
        Assert.Equal(["fit-1", "fit-2", "fit-3"], saved.Items.Select(i => i.BankTransactionId));
        Assert.All(saved.Items, i => Assert.NotNull(i.Fingerprint));
        Assert.Equal(
            [StatementImportMatchStatus.New, StatementImportMatchStatus.New, StatementImportMatchStatus.AlreadyRegistered],
            saved.Items.Select(i => i.MatchStatus));
        Assert.Equal([true, true, false], saved.Items.Select(i => i.IsSelectedByDefault));

        Assert.Equal(saved.Id, result.Id);
        Assert.Equal("AwaitingReview", result.Status);
        Assert.Equal("Ofx", result.SourceType);
        var registered = result.Items[2];
        Assert.Equal("AlreadyRegistered", registered.MatchStatus);
        Assert.True(registered.IsReadOnly);
        Assert.Equal("tx-1", registered.MatchedTransaction!.TransactionId);
        Assert.False(result.Items[0].IsReadOnly);
        await _files.DidNotReceive().AddManyAsync(Arg.Any<IEnumerable<AccountStatementImportFile>>());
    }

    [Fact]
    public async Task CreateAsync_ShouldReturnAccountBalanceAtStatementDate()
    {
        // Arrange: saldo atual 1000; depois de 30/11 houve uma despesa de 60 → saldo em 30/11 era 1060
        ReaderReturns(new OfxStatementTransaction(Date(11, 20), -50m, "PADARIA CENTRAL", "fit-1", "DEBIT"));
        _afterStatementDate.Add(new Transaction
        {
            Id = "tx-later", UserId = UserId, AccountId = AccountId, Type = TransactionType.Expense,
            Amount = 60m, Date = Date(12, 2), Description = "Farmácia"
        });

        // Act
        var result = await _service.CreateAsync(UserId, Request());

        // Assert
        Assert.Equal(1060m, result.AccountBalanceAtStatementDate);
        Assert.Equal(940m, result.Statement!.ClosingBalance);
    }

    [Fact]
    public async Task CreateAsync_WithZeroAmountAndFutureDate_ShouldBlockAndUnselectItems()
    {
        // Arrange
        ReaderReturns(
            new OfxStatementTransaction(Date(11, 20), 0m, "ESTORNO", "fit-1", "OTHER"),
            new OfxStatementTransaction(Date(12, 10), -30m, "AGENDADO", "fit-2", "DEBIT"),
            new OfxStatementTransaction(Date(8, 1), -30m, "MUITO ANTIGO", "fit-3", "DEBIT"));

        // Act
        var result = await _service.CreateAsync(UserId, Request());

        // Assert
        Assert.All(result.Items, i => Assert.False(i.IsSelectedByDefault));
        Assert.Contains(result.Items[0].Warnings, w => w.Code == "InvalidAmount" && w.IsBlocking);
        Assert.Contains(result.Items[1].Warnings, w => w.Code == "FutureDate" && w.IsBlocking);
        Assert.Contains(result.Items[2].Warnings, w => w.Code == "OutOfAllowedPeriod" && w.IsBlocking);
    }

    [Fact]
    public async Task CreateAsync_ShouldSuggestCategoryOfMostRecentTransactionWithSameDescriptionAndType()
    {
        // Arrange
        _userCategories.AddRange([
            new Category { Id = "cat-food-old", UserId = UserId, Type = CategoryType.Expense },
            new Category { Id = "cat-food", UserId = UserId, Type = CategoryType.Expense },
            new Category { Id = "cat-salary", UserId = UserId, Type = CategoryType.Income },
            new Category { Id = "cat-deleted", UserId = UserId, Type = CategoryType.Income, IsDeleted = true }
        ]);
        _history.AddRange([
            new Transaction { UserId = UserId, Type = TransactionType.Expense, Description = "Padaria Central", CategoryId = "cat-food-old", Date = Date(9, 1) },
            new Transaction { UserId = UserId, Type = TransactionType.Expense, Description = "PADARIA CENTRAL", CategoryId = "cat-food", Date = Date(11, 1) },
            // Mesma descrição, mas receita: não serve para o débito
            new Transaction { UserId = UserId, Type = TransactionType.Income, Description = "PADARIA CENTRAL", CategoryId = "cat-salary", Date = Date(11, 15) },
            // Categoria excluída não é sugerida
            new Transaction { UserId = UserId, Type = TransactionType.Income, Description = "PIX RECEBIDO ANA", CategoryId = "cat-deleted", Date = Date(11, 10) }
        ]);
        ReaderReturns(
            new OfxStatementTransaction(Date(11, 20), -50m, "PADARIA CENTRAL", "fit-1", "DEBIT"),
            new OfxStatementTransaction(Date(11, 21), 80m, "PIX RECEBIDO ANA", "fit-2", "CREDIT"),
            new OfxStatementTransaction(Date(11, 22), -20m, "LOJA NOVA", "fit-3", "DEBIT"));

        // Act
        var result = await _service.CreateAsync(UserId, Request());

        // Assert
        Assert.Equal(["cat-food", null, null], result.Items.Select(i => i.CategoryId));
    }

    [Fact]
    public async Task CreateAsync_WithPeriodAlreadyImported_ShouldAddInformativeWarning()
    {
        // Arrange
        ReaderReturns(new OfxStatementTransaction(Date(11, 20), -50m, "PADARIA CENTRAL", "fit-1", "DEBIT"));
        _imports.GetConfirmedOverlappingAsync(UserId, AccountId, Arg.Any<DateTime>(), Arg.Any<DateTime>())
            .Returns([new AccountStatementImport { Id = ImportId, UserId = UserId, AccountId = AccountId, ConfirmedAt = Date(11, 5) }]);

        // Act
        var result = await _service.CreateAsync(UserId, Request());

        // Assert
        var warning = Assert.Single(result.Warnings);
        Assert.Equal("PeriodAlreadyImported", warning.Code);
        Assert.False(warning.IsBlocking);
    }

    [Theory]
    [InlineData("nao-e-object-id")]
    [InlineData("64b7f0c2a1b2c3d4e5f60700")]
    public async Task CreateAsync_WhenAccountDoesNotExist_ShouldThrowNotFoundWithoutReading(string accountId)
    {
        // Act & Assert
        var ex = await Assert.ThrowsAsync<KeyNotFoundException>(() => _service.CreateAsync(UserId, Request(accountId)));
        Assert.Equal(AccountStatementImportService.AccountNotFoundMessage, ex.Message);
        _reader.DidNotReceive().Read(Arg.Any<byte[]>());
        await AssertNothingCreatedAsync();
    }

    [Fact]
    public async Task CreateAsync_WhenAccountIsFromAnotherUser_ShouldThrowNotFound()
    {
        // Arrange
        _account.UserId = "user-2";

        // Act & Assert
        await Assert.ThrowsAsync<KeyNotFoundException>(() => _service.CreateAsync(UserId, Request()));
        await AssertNothingCreatedAsync();
    }

    [Fact]
    public async Task CreateAsync_WhenAccountIsDeleted_ShouldThrowNotFound()
    {
        // Arrange
        _account.IsDeleted = true;

        // Act & Assert
        await Assert.ThrowsAsync<KeyNotFoundException>(() => _service.CreateAsync(UserId, Request()));
        await AssertNothingCreatedAsync();
    }

    [Fact]
    public async Task CreateAsync_WithCashAccount_ShouldThrowValidation()
    {
        // Arrange
        _account.Type = AccountType.Cash;

        // Act & Assert
        var ex = await Assert.ThrowsAsync<StatementImportValidationException>(() => _service.CreateAsync(UserId, Request()));
        Assert.Equal(AccountStatementImportEligibilityService.UnsupportedAccountTypeMessage, ex.Message);
        _reader.DidNotReceive().Read(Arg.Any<byte[]>());
        await AssertNothingCreatedAsync();
    }

    [Fact]
    public async Task CreateAsync_WithSyncedAccount_ShouldThrowConflictWithoutReading()
    {
        // Arrange
        _eligibility.IsSyncedByOpenFinanceAsync(UserId, AccountId).Returns(true);

        // Act & Assert
        var ex = await Assert.ThrowsAsync<StatementImportConflictException>(() => _service.CreateAsync(UserId, Request()));
        Assert.Equal(AccountStatementImportEligibilityService.SyncedAccountMessage, ex.Message);
        _reader.DidNotReceive().Read(Arg.Any<byte[]>());
        await AssertNothingCreatedAsync();
    }

    [Fact]
    public async Task CreateAsync_WithActiveImportOnAccount_ShouldThrowConflict()
    {
        // Arrange
        _imports.GetActiveByAccountAsync(UserId, AccountId)
            .Returns(new AccountStatementImport { Id = ImportId, UserId = UserId, AccountId = AccountId, Status = StatementImportStatus.Processing });

        // Act & Assert
        var ex = await Assert.ThrowsAsync<StatementImportConflictException>(() => _service.CreateAsync(UserId, Request()));
        Assert.Equal(AccountStatementImportService.ActiveImportMessage, ex.Message);
        await AssertNothingCreatedAsync();
    }

    [Fact]
    public async Task CreateAsync_WhenOfxIsInvalid_ShouldPropagateWithoutCreatingJob()
    {
        // Arrange
        _reader.Read(Arg.Any<byte[]>()).Throws(new InvalidStatementFileException("Arquivo inválido."));

        // Act & Assert
        await Assert.ThrowsAsync<InvalidStatementFileException>(() => _service.CreateAsync(UserId, Request()));
        await AssertNothingCreatedAsync();
    }

    [Fact]
    public async Task CreateAsync_WhenOfxHasNoTransactions_ShouldThrowInvalidFile()
    {
        // Arrange
        ReaderReturns();

        // Act & Assert
        var ex = await Assert.ThrowsAsync<InvalidStatementFileException>(() => _service.CreateAsync(UserId, Request()));
        Assert.Equal(AccountStatementImportService.NoTransactionsMessage, ex.Message);
        await AssertNothingCreatedAsync();
    }

    // --- CreateAsync: PDF, imagens e planilha (fila do Worker) ---

    private static StatementImportUploadFileRequestDto Upload(string fileName, string contentType, byte[] content) =>
        new() { FileName = fileName, ContentType = contentType, Content = content };

    private static CreateStatementImportRequestDto UploadRequest(params StatementImportUploadFileRequestDto[] files) =>
        new() { AccountId = AccountId, Files = [.. files] };

    private static readonly byte[] PdfBytes = [.. "%PDF-1.7 extrato"u8];

    [Fact]
    public async Task CreateAsync_WithPdf_ShouldSaveFileThenQueuedJobWithoutReadingOrClassifying()
    {
        // Arrange
        List<AccountStatementImportFile>? savedFiles = null;
        AccountStatementImport? savedJob = null;
        await _files.AddManyAsync(Arg.Do<IEnumerable<AccountStatementImportFile>>(f => savedFiles = f.ToList()));
        await _imports.AddAsync(Arg.Do<AccountStatementImport>(j => savedJob = j));

        // Act
        var result = await _service.CreateAsync(UserId, UploadRequest(Upload("extrato.pdf", "application/pdf", PdfBytes)));

        // Assert
        Assert.NotNull(savedJob);
        Assert.Equal(StatementImportStatus.Queued, savedJob!.Status);
        Assert.Equal(StatementImportSourceType.Pdf, savedJob.SourceType);
        Assert.Equal(1, savedJob.FileCount);
        Assert.Empty(savedJob.Items);
        Assert.Equal("Queued", result.Status);
        Assert.Equal(savedJob.Id, result.Id);

        var file = Assert.Single(savedFiles!);
        Assert.Equal(UserId, file.UserId);
        Assert.Equal(savedJob.Id, file.ImportId);
        Assert.Equal("application/pdf", file.ContentType);
        Assert.Equal(PdfBytes, file.Content);
        Assert.Equal(PdfBytes.LongLength, file.SizeBytes);

        _reader.DidNotReceive().Read(Arg.Any<byte[]>());
        await _transactions.DidNotReceive().GetByAccountInPeriodAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<DateTime?>());
        Received.InOrder(() =>
        {
            _files.AddManyAsync(Arg.Any<IEnumerable<AccountStatementImportFile>>());
            _imports.AddAsync(Arg.Any<AccountStatementImport>());
        });
    }

    [Fact]
    public async Task CreateAsync_WithImages_ShouldNormalizeEachImageKeepingOrder()
    {
        // Arrange
        _imageNormalization.Normalize(Arg.Is<byte[]>(b => b[3] == 1)).Returns(new NormalizedImage([10], "image/jpeg", 100, 200));
        _imageNormalization.Normalize(Arg.Is<byte[]>(b => b[3] == 2)).Returns(new NormalizedImage([20, 21], "image/jpeg", 100, 200));
        List<AccountStatementImportFile>? savedFiles = null;
        await _files.AddManyAsync(Arg.Do<IEnumerable<AccountStatementImportFile>>(f => savedFiles = f.ToList()));

        // Act
        var result = await _service.CreateAsync(UserId, UploadRequest(
            Upload("a.png", "image/png", [0x89, 0x50, 0x4E, 1]),
            Upload("b.jpg", "image/jpeg", [0xFF, 0xD8, 0xFF, 2])));

        // Assert
        Assert.Equal("Images", result.SourceType);
        Assert.Equal(2, result.FileCount);
        Assert.Equal(2, savedFiles!.Count);
        Assert.Equal([0, 1], savedFiles.Select(f => f.Order));
        Assert.Equal(new byte[] { 10 }, savedFiles[0].Content);
        Assert.Equal(new byte[] { 20, 21 }, savedFiles[1].Content);
        Assert.All(savedFiles, f => Assert.Equal("image/jpeg", f.ContentType));
    }

    [Fact]
    public async Task CreateAsync_WithSpreadsheet_ShouldSaveOnlyConvertedText()
    {
        // Arrange
        _spreadsheetExtractor.Extract(Arg.Any<byte[]>()).Returns(new SpreadsheetContent(
            [new SpreadsheetSheet("Extrato", [new SpreadsheetRow(3, ["01/11/2026", "PADARIA", "-12.5"])])],
            HasTruncatedCells: false));
        List<AccountStatementImportFile>? savedFiles = null;
        await _files.AddManyAsync(Arg.Do<IEnumerable<AccountStatementImportFile>>(f => savedFiles = f.ToList()));

        // Act
        var result = await _service.CreateAsync(UserId, UploadRequest(Upload(
            "extrato.xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", [0x50, 0x4B, 0x03, 0x04])));

        // Assert
        Assert.Equal("Spreadsheet", result.SourceType);
        var file = Assert.Single(savedFiles!);
        Assert.Equal(SpreadsheetText.ContentType, file.ContentType);
        var text = System.Text.Encoding.UTF8.GetString(file.Content);
        Assert.Contains("[Aba: Extrato]", text);
        Assert.Contains("3\t01/11/2026\tPADARIA\t-12.5", text);
    }

    [Fact]
    public async Task CreateAsync_WithPdfAndActiveImportOnAccount_ShouldThrowConflictWithoutSavingFiles()
    {
        // Arrange
        _imports.GetActiveByAccountAsync(UserId, AccountId)
            .Returns(new AccountStatementImport { Id = ImportId, UserId = UserId, AccountId = AccountId, Status = StatementImportStatus.Queued });

        // Act & Assert
        var ex = await Assert.ThrowsAsync<StatementImportConflictException>(
            () => _service.CreateAsync(UserId, UploadRequest(Upload("extrato.pdf", "application/pdf", PdfBytes))));
        Assert.Equal(AccountStatementImportService.ActiveImportMessage, ex.Message);
        await AssertNothingCreatedAsync();
    }

    [Fact]
    public async Task CreateAsync_WithPdfForSyncedAccount_ShouldThrowConflictWithoutSavingFiles()
    {
        // Arrange
        _eligibility.IsSyncedByOpenFinanceAsync(UserId, AccountId).Returns(true);

        // Act & Assert
        var ex = await Assert.ThrowsAsync<StatementImportConflictException>(
            () => _service.CreateAsync(UserId, UploadRequest(Upload("extrato.pdf", "application/pdf", PdfBytes))));
        Assert.Equal(AccountStatementImportEligibilityService.SyncedAccountMessage, ex.Message);
        await AssertNothingCreatedAsync();
    }

    [Fact]
    public async Task CreateAsync_WhenImageIsInvalid_ShouldPropagateWithoutSavingAnything()
    {
        // Arrange
        _imageNormalization.Normalize(Arg.Any<byte[]>()).Throws(new ImageNormalizationException("Imagem corrompida."));

        // Act & Assert
        await Assert.ThrowsAsync<ImageNormalizationException>(
            () => _service.CreateAsync(UserId, UploadRequest(Upload("a.jpg", "image/jpeg", [0xFF, 0xD8, 0xFF, 1]))));
        await AssertNothingCreatedAsync();
    }

    [Fact]
    public async Task CreateAsync_WhenJobCannotBeSaved_ShouldRemoveSavedFiles()
    {
        // Arrange
        _imports.AddAsync(Arg.Any<AccountStatementImport>()).Throws(new InvalidOperationException("Mongo indisponível"));

        // Act
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => _service.CreateAsync(UserId, UploadRequest(Upload("extrato.pdf", "application/pdf", PdfBytes))));

        // Assert
        await _files.Received(1).AddManyAsync(Arg.Any<IEnumerable<AccountStatementImportFile>>());
        await _files.Received(1).DeleteByImportAsync(UserId, Arg.Any<string>());
    }

    // --- GetByIdAsync / GetRecentAsync ---

    [Fact]
    public async Task GetByIdAsync_WhenImportIsNotFromUser_ShouldThrowNotFound()
    {
        // Arrange: o repositório filtra por usuário e não encontra
        _imports.GetByIdForUserAsync(UserId, ImportId).Returns((AccountStatementImport?)null);

        // Act & Assert
        var ex = await Assert.ThrowsAsync<KeyNotFoundException>(() => _service.GetByIdAsync(UserId, ImportId));
        Assert.Equal(AccountStatementImportService.ImportNotFoundMessage, ex.Message);
    }

    [Fact]
    public async Task GetByIdAsync_AwaitingReview_ShouldIncludeAccountBalanceAtStatementDate()
    {
        // Arrange
        _imports.GetByIdForUserAsync(UserId, ImportId).Returns(new AccountStatementImport
        {
            Id = ImportId, UserId = UserId, AccountId = AccountId, Status = StatementImportStatus.AwaitingReview,
            Statement = new StatementImportDocumentInfo { ClosingBalance = 900m, ClosingBalanceDate = Date(11, 30) }
        });

        // Act
        var result = await _service.GetByIdAsync(UserId, ImportId);

        // Assert
        Assert.Equal(1000m, result.AccountBalanceAtStatementDate);
    }

    [Fact]
    public async Task GetByIdAsync_Confirmed_ShouldNotCalculateBalance()
    {
        // Arrange
        _imports.GetByIdForUserAsync(UserId, ImportId).Returns(new AccountStatementImport
        {
            Id = ImportId, UserId = UserId, AccountId = AccountId, Status = StatementImportStatus.Confirmed,
            Statement = new StatementImportDocumentInfo { ClosingBalance = 900m, ClosingBalanceDate = Date(11, 30) },
            Result = new StatementImportConfirmationResult { CreatedCount = 2, SkippedCount = 1, NetAmount = -40m }
        });

        // Act
        var result = await _service.GetByIdAsync(UserId, ImportId);

        // Assert
        Assert.Null(result.AccountBalanceAtStatementDate);
        Assert.Equal(-40m, result.Result!.NetAmount);
        await _accounts.DidNotReceive().GetByIdAsync(Arg.Any<string>());
    }

    [Fact]
    public async Task GetRecentAsync_ShouldReturnOnlyUserImports()
    {
        // Arrange
        _imports.GetRecentByUserAsync(UserId, AccountStatementImportService.RecentLimit).Returns([
            new AccountStatementImport { Id = "a", UserId = UserId, AccountId = AccountId },
            new AccountStatementImport { Id = "b", UserId = "user-2", AccountId = AccountId },
            new AccountStatementImport { Id = "c", UserId = UserId, AccountId = AccountId, IsDeleted = true }
        ]);

        // Act
        var result = await _service.GetRecentAsync(UserId);

        // Assert
        Assert.Equal(["a"], result.Select(r => r.Id));
    }

    // --- GetAccountsAsync ---

    [Fact]
    public async Task GetAccountsAsync_ShouldMapSyncedAccountWithBlockedReason()
    {
        // Arrange
        _eligibility.GetAccountsAsync(UserId).Returns([
            new StatementImportAccount(new Account { Id = "free", Name = "Poupança", Type = AccountType.Savings, Balance = 10m }, false),
            new StatementImportAccount(new Account { Id = "synced", Name = "Banco", Type = AccountType.Checking }, true)
        ]);

        // Act
        var result = await _service.GetAccountsAsync(UserId);

        // Assert
        Assert.Equal("Savings", result[0].Type);
        Assert.False(result[0].IsSyncedByOpenFinance);
        Assert.Null(result[0].BlockedReason);
        Assert.True(result[1].IsSyncedByOpenFinance);
        Assert.Equal(AccountStatementImportEligibilityService.SyncedAccountMessage, result[1].BlockedReason);
    }

    // --- DiscardAsync ---

    [Theory]
    [InlineData(StatementImportStatus.AwaitingReview)]
    [InlineData(StatementImportStatus.Failed)]
    public async Task DiscardAsync_InReviewOrFailed_ShouldMarkDiscarded(StatementImportStatus status)
    {
        // Arrange
        var job = new AccountStatementImport { Id = ImportId, UserId = UserId, AccountId = AccountId, Status = status };
        _imports.GetByIdForUserAsync(UserId, ImportId).Returns(job);

        // Act
        await _service.DiscardAsync(UserId, ImportId);

        // Assert
        await _imports.Received(1).UpdateAsync(Arg.Is<AccountStatementImport>(j =>
            j.Id == ImportId && j.Status == StatementImportStatus.Discarded && j.IsDeleted));
        await _files.Received(1).DeleteByImportAsync(UserId, ImportId);
    }

    [Theory]
    [InlineData(StatementImportStatus.Queued)]
    [InlineData(StatementImportStatus.Processing)]
    [InlineData(StatementImportStatus.Confirming)]
    [InlineData(StatementImportStatus.Confirmed)]
    public async Task DiscardAsync_InOtherStates_ShouldThrowConflict(StatementImportStatus status)
    {
        // Arrange
        _imports.GetByIdForUserAsync(UserId, ImportId)
            .Returns(new AccountStatementImport { Id = ImportId, UserId = UserId, Status = status });

        // Act & Assert
        await Assert.ThrowsAsync<StatementImportConflictException>(() => _service.DiscardAsync(UserId, ImportId));
        await _imports.DidNotReceive().UpdateAsync(Arg.Any<AccountStatementImport>());
    }

    [Fact]
    public async Task DiscardAsync_WhenJobChangedConcurrently_ShouldThrowConflict()
    {
        // Arrange
        _imports.GetByIdForUserAsync(UserId, ImportId)
            .Returns(new AccountStatementImport { Id = ImportId, UserId = UserId, Status = StatementImportStatus.AwaitingReview });
        _imports.UpdateAsync(Arg.Any<AccountStatementImport>()).ThrowsAsync(new ConcurrencyException("mudou"));

        // Act & Assert
        await Assert.ThrowsAsync<StatementImportConflictException>(() => _service.DiscardAsync(UserId, ImportId));
        await _files.DidNotReceive().DeleteByImportAsync(Arg.Any<string>(), Arg.Any<string>());
    }

    [Fact]
    public async Task DiscardAsync_WhenImportIsNotFromUser_ShouldThrowNotFound()
    {
        // Act & Assert
        await Assert.ThrowsAsync<KeyNotFoundException>(() => _service.DiscardAsync(UserId, ImportId));
    }
}
