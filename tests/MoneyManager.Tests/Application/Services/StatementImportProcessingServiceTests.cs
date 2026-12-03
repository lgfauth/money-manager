using MoneyManager.Application.Services;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Exceptions;
using MoneyManager.Domain.Interfaces;
using MoneyManager.Observability;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace MoneyManager.Tests.Application.Services;

public class StatementImportProcessingServiceTests
{
    private const string UserId = "user-1";
    private const string AccountId = "64b7f0c2a1b2c3d4e5f60718";
    private static readonly DateTime Now = new(2026, 12, 3, 15, 0, 0, DateTimeKind.Utc);
    private static readonly DateOnly Today = new(2026, 12, 3);
    private static readonly StatementImportProcessingSettings Settings = new();

    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly IRepository<Account> _accounts = Substitute.For<IRepository<Account>>();
    private readonly IRepository<Category> _categories = Substitute.For<IRepository<Category>>();
    private readonly ITransactionRepository _transactions = Substitute.For<ITransactionRepository>();
    private readonly IAccountStatementImportRepository _imports = Substitute.For<IAccountStatementImportRepository>();
    private readonly IAccountStatementImportFileRepository _files = Substitute.For<IAccountStatementImportFileRepository>();
    private readonly IStatementDocumentAnalysisService _analysis = Substitute.For<IStatementDocumentAnalysisService>();
    private readonly IStatementImportReviewService _review = Substitute.For<IStatementImportReviewService>();
    private readonly IAccountStatementImportEligibilityService _eligibility = Substitute.For<IAccountStatementImportEligibilityService>();
    private readonly IProcessLogger _logger = Substitute.For<IProcessLogger>();
    private readonly StatementImportProcessingService _service;

    private readonly Account _account = new() { Id = AccountId, UserId = UserId, Name = "Conta", Type = AccountType.Checking };
    private readonly List<Category> _userCategories = [];
    private readonly List<Transaction> _history = [];

    public StatementImportProcessingServiceTests()
    {
        _unitOfWork.Accounts.Returns(_accounts);
        _unitOfWork.Categories.Returns(_categories);
        _unitOfWork.Transactions.Returns(_transactions);
        _unitOfWork.AccountStatementImports.Returns(_imports);
        _unitOfWork.AccountStatementImportFiles.Returns(_files);

        _accounts.GetByIdAsync(AccountId).Returns(_account);
        _categories.GetByUserIdAsync(UserId).Returns(_ => _userCategories);
        _transactions.GetByUserFromDateAsync(UserId, Arg.Any<DateTime>()).Returns(_ => _history);
        _imports.GetStuckProcessingAsync(Arg.Any<DateTime>()).Returns([]);
        _imports.GetQueuedCreatedBeforeAsync(Arg.Any<DateTime>()).Returns([]);
        _imports.ClaimNextQueuedAsync(Arg.Any<DateTime>()).Returns((AccountStatementImport?)null);
        _eligibility.IsSyncedByOpenFinanceAsync(UserId, AccountId).Returns(false);

        _service = new StatementImportProcessingService(_unitOfWork, _analysis, _review, _eligibility, _logger);
    }

    // --- Helpers ---

    private static AccountStatementImport Job(
        int attempts = 0,
        StatementImportStatus status = StatementImportStatus.Processing,
        StatementImportSourceType sourceType = StatementImportSourceType.Pdf,
        int fileCount = 1) => new()
    {
        UserId = UserId,
        AccountId = AccountId,
        Status = status,
        SourceType = sourceType,
        FileCount = fileCount,
        Attempts = attempts,
        ProcessingStartedAt = Now.AddMinutes(-1)
    };

    private AccountStatementImport Claim(AccountStatementImport job, bool withFiles = true, byte[]? content = null, string contentType = "application/pdf")
    {
        _imports.ClaimNextQueuedAsync(Now).Returns(job, (AccountStatementImport?)null);
        _files.GetByImportAsync(UserId, job.Id).Returns(withFiles
            ? [new AccountStatementImportFile { UserId = UserId, ImportId = job.Id, ContentType = contentType, Content = content ?? [1, 2, 3] }]
            : []);
        return job;
    }

    private static StatementDocumentItemDto Item(
        string description, decimal amount, TransactionType type, int day = 20, int month = 11, int? year = 2026,
        decimal? confidence = null, StatementDocumentSourceDto? source = null, string? category = null) =>
        new(new StatementDocumentDateDto(day, month, year), description, amount, type, source, category, confidence);

    private static StatementDocumentAnalysisResultDto Result(
        decimal? opening, decimal? closing, IReadOnlyList<string>? issues = null, params StatementDocumentItemDto[] items) =>
        new(new StatementDocumentInfoDto("Banco X", "0001", "12345-6",
                new StatementDocumentDateDto(1, 11, 2026), new StatementDocumentDateDto(30, 11, 2026),
                opening, closing, new StatementDocumentDateDto(30, 11, 2026)),
            items, issues ?? []);

    // Saldo 1000 + 500 − 100 = 1400: confere
    private static StatementDocumentAnalysisResultDto Matching() => Result(1000m, 1400m, null,
        Item("SALARIO EMPRESA", 500m, TransactionType.Income),
        Item("PADARIA CENTRAL", 100m, TransactionType.Expense));

    private void AnalysisReturns(params StatementDocumentAnalysisResultDto[] results) =>
        _analysis.AnalyzeAsync(Arg.Any<StatementDocumentAnalysisRequestDto>(), Arg.Any<CancellationToken>())
            .Returns(results[0], results.Skip(1).ToArray());

    private Task<StatementImportProcessingSummary> Run(StatementImportProcessingSettings? settings = null, CancellationToken ct = default) =>
        _service.ProcessPendingAsync(Now, Today, settings ?? Settings, ct);

    private async Task AssertFailedWithoutAnalysisAsync(AccountStatementImport job, string message)
    {
        Assert.Equal(StatementImportStatus.Failed, job.Status);
        Assert.Equal(message, job.ErrorMessage);
        await _analysis.DidNotReceive().AnalyzeAsync(Arg.Any<StatementDocumentAnalysisRequestDto>(), Arg.Any<CancellationToken>());
        await _files.Received(1).DeleteByImportAsync(UserId, job.Id);
    }

    // --- Sucesso ---

    [Fact]
    public async Task ProcessPendingAsync_WithMatchingRead_ShouldSaveReviewWithStatementAndItemsAndDeleteFiles()
    {
        // Arrange
        var job = Claim(Job());
        AnalysisReturns(Matching());

        // Act
        var summary = await Run();

        // Assert
        Assert.Equal(1, summary.Succeeded);
        Assert.Equal(StatementImportStatus.AwaitingReview, job.Status);
        Assert.Null(job.ErrorMessage);
        Assert.NotNull(job.ProcessedAt);

        Assert.Equal("Banco X", job.Statement!.BankName);
        Assert.Equal("0001", job.Statement.Agency);
        Assert.Equal("12345-6", job.Statement.AccountNumber);
        Assert.Equal(new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc), job.Statement.PeriodStart);
        Assert.Equal(new DateTime(2026, 11, 30, 0, 0, 0, DateTimeKind.Utc), job.Statement.PeriodEnd);
        Assert.Equal(1000m, job.Statement.OpeningBalance);
        Assert.Equal(1400m, job.Statement.ClosingBalance);
        Assert.Equal(new DateTime(2026, 11, 30, 0, 0, 0, DateTimeKind.Utc), job.Statement.ClosingBalanceDate);

        Assert.Equal(2, job.Items.Count);
        Assert.Equal(TransactionType.Income, job.Items[0].Type);
        Assert.Equal(500m, job.Items[0].Amount);
        Assert.Equal(new DateTime(2026, 11, 20, 0, 0, 0, DateTimeKind.Utc), job.Items[0].Date);
        Assert.Equal(TransactionType.Expense, job.Items[1].Type);
        Assert.Empty(job.Warnings);

        // Regras e comparação aplicadas uma vez, sobre a leitura escolhida
        await _review.Received(1).ApplyAsync(job, Today);
        await _imports.Received().UpdateAsync(job);
        await _files.Received(1).DeleteByImportAsync(UserId, job.Id);
        await _analysis.Received(1).AnalyzeAsync(Arg.Any<StatementDocumentAnalysisRequestDto>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ProcessPendingAsync_ShouldSendIncomeAndExpenseCategoriesAndTodayToAnalysis()
    {
        // Arrange
        _userCategories.AddRange([
            new Category { Id = "c-in", UserId = UserId, Name = "Salário", Type = CategoryType.Income },
            new Category { Id = "c-ex", UserId = UserId, Name = "Mercado", Type = CategoryType.Expense },
            new Category { Id = "c-del", UserId = UserId, Name = "Antiga", Type = CategoryType.Expense, IsDeleted = true }
        ]);
        Claim(Job());
        StatementDocumentAnalysisRequestDto? request = null;
        _analysis.AnalyzeAsync(Arg.Do<StatementDocumentAnalysisRequestDto>(r => request = r), Arg.Any<CancellationToken>())
            .Returns(Matching());

        // Act
        await Run();

        // Assert
        Assert.NotNull(request);
        Assert.Equal(Today, request!.Today);
        Assert.Equal(StatementImportSourceType.Pdf, request.SourceType);
        Assert.Equal(["Salário"], request.IncomeCategoryNames!);
        Assert.Equal(["Mercado"], request.ExpenseCategoryNames!);
        Assert.Null(request.Model);
        Assert.Equal(new byte[] { 1, 2, 3 }, Assert.Single(request.Files).Content);
    }

    [Fact]
    public async Task ProcessPendingAsync_WithoutUserCategories_ShouldSendDefaultListsOfEachType()
    {
        // Arrange
        Claim(Job());
        StatementDocumentAnalysisRequestDto? request = null;
        _analysis.AnalyzeAsync(Arg.Do<StatementDocumentAnalysisRequestDto>(r => request = r), Arg.Any<CancellationToken>())
            .Returns(Matching());

        // Act
        await Run();

        // Assert
        var defaults = MoneyManager.Domain.Seeds.DefaultCategorySeed.Categories;
        Assert.NotEmpty(request!.IncomeCategoryNames!);
        Assert.Equal(defaults.Where(c => c.Type == CategoryType.Income).Select(c => c.Name), request.IncomeCategoryNames!);
        Assert.Equal(defaults.Where(c => c.Type == CategoryType.Expense).Select(c => c.Name), request.ExpenseCategoryNames!);
    }

    [Fact]
    public async Task ProcessPendingAsync_ShouldMatchCategoryHintOfItemTypeAndPreferHistory()
    {
        // Arrange
        _userCategories.AddRange([
            new Category { Id = "c-sal", UserId = UserId, Name = "Salário", Type = CategoryType.Income },
            new Category { Id = "c-ali", UserId = UserId, Name = "Alimentação", Type = CategoryType.Expense },
            new Category { Id = "c-pad", UserId = UserId, Name = "Padaria", Type = CategoryType.Expense }
        ]);
        _history.Add(new Transaction
        {
            UserId = UserId, AccountId = AccountId, Type = TransactionType.Expense, CategoryId = "c-pad",
            Description = "Padaria Central", Date = new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc)
        });
        var job = Claim(Job());
        AnalysisReturns(Result(1000m, 1400m, null,
            Item("SALARIO EMPRESA", 500m, TransactionType.Income, category: "salario"),
            Item("PADARIA CENTRAL", 100m, TransactionType.Expense, category: "Alimentação"),
            Item("TRANSF RECEBIDA", 0.01m, TransactionType.Income, category: "Alimentação")));

        // Act
        await Run();

        // Assert — dica casa por nome normalizado; histórico vence a dica; dica de outro tipo é ignorada
        Assert.Equal("c-sal", job.Items[0].CategoryId);
        Assert.Equal("c-pad", job.Items[1].CategoryId);
        Assert.Null(job.Items[2].CategoryId);
        Assert.Equal("Alimentação", job.Items[2].CategoryHint);
    }

    // --- Conferência de saldos e releitura ---

    [Fact]
    public async Task ProcessPendingAsync_WhenFirstReadDivergesAndSecondMatches_ShouldUseSecondWithoutWarning()
    {
        // Arrange
        var job = Claim(Job());
        var divergent = Result(1000m, 1400m, null, Item("SALARIO EMPRESA", 500m, TransactionType.Income));
        AnalysisReturns(divergent, Matching());

        // Act
        await Run();

        // Assert
        await _analysis.Received(2).AnalyzeAsync(Arg.Any<StatementDocumentAnalysisRequestDto>(), Arg.Any<CancellationToken>());
        Assert.Equal(2, job.Items.Count);
        Assert.DoesNotContain(job.Warnings, w => w.Code == StatementImportWarningCode.BalanceMismatch);
        Assert.Equal(0, job.Attempts);
    }

    [Fact]
    public async Task ProcessPendingAsync_WhenNoReadMatches_ShouldReadWithFallbackAndUseSmallestDivergenceWithWarning()
    {
        // Arrange — divergências 400,01; 50,01; 300 e 200 (a da segunda leitura é a menor)
        var job = Claim(Job());
        AnalysisReturns(
            Result(1000m, 1400m, null, Item("A", 0.01m, TransactionType.Expense)),
            Result(1000m, 1400m, null, Item("A", 450m, TransactionType.Income), Item("B", 0.01m, TransactionType.Income)),
            Result(1000m, 1400m, null, Item("A", 100m, TransactionType.Income)),
            Result(1000m, 1400m, null, Item("A", 200m, TransactionType.Income)));
        var models = new List<string?>();
        await _analysis.AnalyzeAsync(Arg.Do<StatementDocumentAnalysisRequestDto>(r => models.Add(r.Model)), Arg.Any<CancellationToken>());

        // Act
        await Run();

        // Assert
        Assert.Equal(new List<string?> { null, null, null, Settings.FallbackModel }, models);
        Assert.Equal(StatementImportStatus.AwaitingReview, job.Status);
        Assert.Equal(2, job.Items.Count);
        Assert.Equal(450m, job.Items[0].Amount);
        var warning = Assert.Single(job.Warnings, w => w.Code == StatementImportWarningCode.BalanceMismatch);
        Assert.False(warning.IsBlocking);
        Assert.Contains("50,01", warning.Message);
        // Releitura não conta como tentativa de falha
        Assert.Equal(0, job.Attempts);
    }

    [Fact]
    public async Task ProcessPendingAsync_WithoutBothBalances_ShouldReadOnce()
    {
        // Arrange
        var job = Claim(Job());
        AnalysisReturns(Result(null, 1400m, null, Item("A", 1m, TransactionType.Income)));

        // Act
        await Run();

        // Assert
        await _analysis.Received(1).AnalyzeAsync(Arg.Any<StatementDocumentAnalysisRequestDto>(), Arg.Any<CancellationToken>());
        Assert.Equal(StatementImportStatus.AwaitingReview, job.Status);
        Assert.Empty(job.Warnings);
    }

    [Fact]
    public async Task ProcessPendingAsync_WithBalanceWithinOneCent_ShouldAcceptFirstRead()
    {
        // Arrange — 1000 + 400,01 = 1400,01 contra 1400: diferença de R$ 0,01
        Claim(Job());
        AnalysisReturns(Result(1000m, 1400m, null, Item("A", 400.01m, TransactionType.Income)));

        // Act
        await Run();

        // Assert
        await _analysis.Received(1).AnalyzeAsync(Arg.Any<StatementDocumentAnalysisRequestDto>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ProcessPendingAsync_WhenRereadFailsTransiently_ShouldKeepBestReadWithoutRetrying()
    {
        // Arrange
        var job = Claim(Job());
        _analysis.AnalyzeAsync(Arg.Any<StatementDocumentAnalysisRequestDto>(), Arg.Any<CancellationToken>())
            .Returns(
                _ => Result(1000m, 1400m, null, Item("A", 300m, TransactionType.Income)),
                _ => throw new StatementDocumentAnalysisException("indisponível", isTransient: true));

        // Act
        await Run();

        // Assert
        Assert.Equal(StatementImportStatus.AwaitingReview, job.Status);
        Assert.Contains(job.Warnings, w => w.Code == StatementImportWarningCode.BalanceMismatch);
        Assert.Equal(0, job.Attempts);
    }

    [Fact]
    public async Task ProcessPendingAsync_WhenEveryReadHasNoItems_ShouldFailWithNoItemsMessage()
    {
        // Arrange
        var job = Claim(Job());
        AnalysisReturns(Result(1000m, 1000m));

        // Act
        await Run();

        // Assert — leitura vazia é relida, até a de contingência
        await _analysis.Received(4).AnalyzeAsync(Arg.Any<StatementDocumentAnalysisRequestDto>(), Arg.Any<CancellationToken>());
        Assert.Equal(StatementImportStatus.Failed, job.Status);
        Assert.Equal(StatementImportProcessingService.NoItemsMessage, job.ErrorMessage);
        await _files.Received(1).DeleteByImportAsync(UserId, job.Id);
    }

    // --- Itens e alertas ---

    [Fact]
    public async Task ProcessPendingAsync_ShouldTurnIssuesIntoInformativeWarningsAndFlagLowConfidence()
    {
        // Arrange
        var job = Claim(Job());
        AnalysisReturns(Result(null, null, ["Página 2 ilegível"],
            Item("A", 1m, TransactionType.Expense, confidence: 0.3m),
            Item("B", 1m, TransactionType.Expense, confidence: 0.9m)));

        // Act
        await Run();

        // Assert
        var warning = Assert.Single(job.Warnings);
        Assert.Equal(StatementImportWarningCode.UnreadableContent, warning.Code);
        Assert.Equal("Página 2 ilegível", warning.Message);
        Assert.False(warning.IsBlocking);
        Assert.Contains(StatementImportWarningCode.LowConfidence, job.Items[0].Warnings);
        Assert.Empty(job.Items[1].Warnings);
    }

    [Fact]
    public async Task ProcessPendingAsync_WithSpreadsheet_ShouldFlagItemsNotFoundInCitedRowAndTruncatedCells()
    {
        // Arrange
        var text = SpreadsheetText.Format(new SpreadsheetContent(
            [new SpreadsheetSheet("Extrato", [
                new SpreadsheetRow(5, ["20/11/2026", "PADARIA", "-100.00"]),
                new SpreadsheetRow(6, ["21/11/2026", "MERCADO", "-35.50"])
            ])],
            HasTruncatedCells: true));
        var job = Claim(Job(sourceType: StatementImportSourceType.Spreadsheet),
            content: System.Text.Encoding.UTF8.GetBytes(text), contentType: SpreadsheetText.ContentType);
        AnalysisReturns(Result(null, null, null,
            Item("PADARIA", 100m, TransactionType.Expense, source: new StatementDocumentSourceDto(null, null, "Extrato", 5)),
            Item("MERCADO", 99m, TransactionType.Expense, day: 21, source: new StatementDocumentSourceDto(null, null, "Extrato", 6)),
            Item("INVENTADO", 10m, TransactionType.Expense, source: new StatementDocumentSourceDto(null, null, "Extrato", 99))));

        // Act
        await Run();

        // Assert
        Assert.DoesNotContain(StatementImportWarningCode.NotFoundInSpreadsheet, job.Items[0].Warnings);
        Assert.Contains(StatementImportWarningCode.NotFoundInSpreadsheet, job.Items[1].Warnings);
        Assert.Contains(StatementImportWarningCode.NotFoundInSpreadsheet, job.Items[2].Warnings);
        Assert.Contains(job.Warnings, w => w.Code == StatementImportWarningCode.CellTruncated && !w.IsBlocking);
    }

    [Fact]
    public async Task ProcessPendingAsync_ShouldNotLogDescriptionsAmountsOrBankData()
    {
        // Arrange
        Claim(Job());
        AnalysisReturns(Result(1000m, 1400m, ["Página 2 ilegível"],
            Item("PIX JOAO SIGILOSO", 400m, TransactionType.Income)));

        // Act
        await Run();

        // Assert
        var loggedValues = _logger.ReceivedCalls()
            .SelectMany(c => c.GetArguments())
            .OfType<Dictionary<string, object?>>()
            .SelectMany(d => d.Values)
            .Select(v => v?.ToString() ?? string.Empty)
            .ToList();
        Assert.NotEmpty(loggedValues);
        Assert.DoesNotContain(loggedValues, v => v.Contains("SIGILOSO") || v.Contains("12345-6") || v.Contains("Banco X")
                                                 || v.Contains("ilegível") || v is "400" or "1400" or "1000");
    }

    // --- Falhas sem IA ---

    [Fact]
    public async Task ProcessPendingAsync_WhenAccountBecameSynced_ShouldFailWithoutCallingAnalysis()
    {
        // Arrange
        var job = Claim(Job());
        _eligibility.IsSyncedByOpenFinanceAsync(UserId, AccountId).Returns(true);

        // Act
        await Run();

        // Assert
        await AssertFailedWithoutAnalysisAsync(job, AccountStatementImportEligibilityService.SyncedAccountMessage);
    }

    [Theory]
    [InlineData("deleted")]
    [InlineData("other-user")]
    [InlineData("cash")]
    [InlineData("missing")]
    public async Task ProcessPendingAsync_WhenAccountIsNotEligible_ShouldFailWithoutCallingAnalysis(string scenario)
    {
        // Arrange
        var job = Claim(Job());
        switch (scenario)
        {
            case "deleted": _account.IsDeleted = true; break;
            case "other-user": _account.UserId = "outro"; break;
            case "cash": _account.Type = AccountType.Cash; break;
            default: _accounts.GetByIdAsync(AccountId).Returns((Account?)null); break;
        }

        // Act
        await Run();

        // Assert
        await AssertFailedWithoutAnalysisAsync(job, StatementImportProcessingService.AccountNotFoundMessage);
    }

    [Fact]
    public async Task ProcessPendingAsync_WhenFilesExpired_ShouldFailWithoutCallingAnalysis()
    {
        // Arrange
        var job = Claim(Job(), withFiles: false);

        // Act
        await Run();

        // Assert
        await AssertFailedWithoutAnalysisAsync(job, StatementImportProcessingService.ExpiredFilesMessage);
    }

    // --- Falhas da IA ---

    [Fact]
    public async Task ProcessPendingAsync_WhenAnalysisFailsTransiently_ShouldRequeueCountingAttempt()
    {
        // Arrange
        var job = Claim(Job());
        _analysis.AnalyzeAsync(Arg.Any<StatementDocumentAnalysisRequestDto>(), Arg.Any<CancellationToken>())
            .Throws(new StatementDocumentAnalysisException("indisponível", isTransient: true));

        // Act
        var summary = await Run();

        // Assert
        Assert.Equal(1, summary.Retried);
        Assert.Equal(StatementImportStatus.Queued, job.Status);
        Assert.Equal(1, job.Attempts);
        Assert.Null(job.ProcessingStartedAt);
        await _files.DidNotReceive().DeleteByImportAsync(Arg.Any<string>(), Arg.Any<string>());
    }

    [Fact]
    public async Task ProcessPendingAsync_WhenTransientFailureReachesMaxAttempts_ShouldFail()
    {
        // Arrange
        var job = Claim(Job(attempts: 2));
        _analysis.AnalyzeAsync(Arg.Any<StatementDocumentAnalysisRequestDto>(), Arg.Any<CancellationToken>())
            .Throws(new StatementDocumentAnalysisException("indisponível", isTransient: true));

        // Act
        await Run();

        // Assert
        Assert.Equal(StatementImportStatus.Failed, job.Status);
        Assert.Equal(StatementImportProcessingService.TooManyAttemptsMessage, job.ErrorMessage);
        await _files.Received(1).DeleteByImportAsync(UserId, job.Id);
    }

    [Fact]
    public async Task ProcessPendingAsync_WhenAnalysisFailsDefinitively_ShouldFailWithFriendlyMessage()
    {
        // Arrange
        var job = Claim(Job());
        _analysis.AnalyzeAsync(Arg.Any<StatementDocumentAnalysisRequestDto>(), Arg.Any<CancellationToken>())
            .Throws(new StatementDocumentAnalysisException("Envie um período menor.", isTransient: false));

        // Act
        var summary = await Run();

        // Assert
        Assert.Equal(1, summary.Failed);
        Assert.Equal(StatementImportStatus.Failed, job.Status);
        Assert.Equal("Envie um período menor.", job.ErrorMessage);
        Assert.Equal(0, job.Attempts);
    }

    [Fact]
    public async Task ProcessPendingAsync_WhenHostStops_ShouldRequeueWithoutCountingAttempt()
    {
        // Arrange
        var job = Claim(Job());
        using var cts = new CancellationTokenSource();
        _analysis.AnalyzeAsync(Arg.Any<StatementDocumentAnalysisRequestDto>(), Arg.Any<CancellationToken>())
            .Returns<StatementDocumentAnalysisResultDto>(_ =>
            {
                cts.Cancel();
                throw new OperationCanceledException(cts.Token);
            });

        // Act & Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Run(ct: cts.Token));
        Assert.Equal(StatementImportStatus.Queued, job.Status);
        Assert.Equal(0, job.Attempts);
    }

    // --- Recuperação e expiração ---

    [Fact]
    public async Task ProcessPendingAsync_WithStuckJobAndFiles_ShouldRequeueCountingAttempt()
    {
        // Arrange
        var stuck = Job();
        _imports.GetStuckProcessingAsync(Now - Settings.StuckAfter).Returns([stuck]);
        _files.CountByImportAsync(UserId, stuck.Id).Returns(1);

        // Act
        var summary = await Run();

        // Assert
        Assert.Equal(1, summary.Recovered);
        Assert.Equal(StatementImportStatus.Queued, stuck.Status);
        Assert.Equal(1, stuck.Attempts);
    }

    [Fact]
    public async Task ProcessPendingAsync_WithStuckJobWithoutFiles_ShouldFailAsExpired()
    {
        // Arrange
        var stuck = Job();
        _imports.GetStuckProcessingAsync(Arg.Any<DateTime>()).Returns([stuck]);
        _files.CountByImportAsync(UserId, stuck.Id).Returns(0);

        // Act
        await Run();

        // Assert
        Assert.Equal(StatementImportStatus.Failed, stuck.Status);
        Assert.Equal(StatementImportProcessingService.ExpiredFilesMessage, stuck.ErrorMessage);
    }

    [Fact]
    public async Task ProcessPendingAsync_WithOldQueuedJob_ShouldFailAsExpiredWithoutAnalysis()
    {
        // Arrange
        var old = Job(status: StatementImportStatus.Queued);
        _imports.GetQueuedCreatedBeforeAsync(Now - Settings.QueuedExpiration).Returns([old]);

        // Act
        var summary = await Run();

        // Assert
        Assert.Equal(1, summary.Expired);
        await AssertFailedWithoutAnalysisAsync(old, StatementImportProcessingService.ExpiredFilesMessage);
    }

    [Fact]
    public async Task HasPendingWorkAsync_ShouldReflectQueuedOrStuckJobs()
    {
        // Arrange
        _imports.AnyQueuedAsync().Returns(false);

        // Act & Assert
        Assert.False(await _service.HasPendingWorkAsync(Now, Settings));

        _imports.GetStuckProcessingAsync(Arg.Any<DateTime>()).Returns([Job()]);
        Assert.True(await _service.HasPendingWorkAsync(Now, Settings));
    }

    // --- Datas sem ano ---

    [Theory]
    // Com ano: usado como veio
    [InlineData(5, 2, 2025, "2026-11-01", "2026-11-30", "2025-02-05")]
    // Sem ano: ano do fim do período
    [InlineData(15, 11, null, "2026-11-01", "2026-11-30", "2026-11-15")]
    // Extrato que vira o ano: dezembro fica no ano anterior ao fim do período
    [InlineData(28, 12, null, "2026-12-01", "2027-01-31", "2026-12-28")]
    [InlineData(10, 1, null, "2026-12-01", "2027-01-31", "2027-01-10")]
    // Sem período: ano de hoje, recuando se ficar no futuro
    [InlineData(20, 11, null, null, null, "2026-11-20")]
    [InlineData(20, 12, null, null, null, "2025-12-20")]
    // Só o início do período: avança o ano se ficar antes dele
    [InlineData(5, 1, null, "2026-12-01", null, "2027-01-05")]
    public void ResolveDate_ShouldApplyYearRules(int day, int month, int? year, string? start, string? end, string expected)
    {
        // Arrange
        static DateTime? Parse(string? s) => s is null ? null : DateTime.SpecifyKind(DateTime.Parse(s), DateTimeKind.Utc);

        // Act
        var date = StatementImportProcessingService.ResolveDate(
            new StatementDocumentDateDto(day, month, year), Parse(start), Parse(end), Today);

        // Assert
        Assert.Equal(Parse(expected), date);
    }

    [Fact]
    public void ResolveDate_WithImpossibleDate_ShouldReturnNull()
    {
        // Act & Assert — 29/02 sem ano num período de ano comum
        Assert.Null(StatementImportProcessingService.ResolveDate(
            new StatementDocumentDateDto(29, 2, null), null, new DateTime(2026, 3, 31, 0, 0, 0, DateTimeKind.Utc), Today));
    }

    [Fact]
    public void BuildRead_ShouldResolvePeriodWithoutYearAndKeepAmountsPositive()
    {
        // Arrange
        var analysis = new StatementDocumentAnalysisResultDto(
            new StatementDocumentInfoDto(null, null, null, new StatementDocumentDateDto(1, 11, null),
                new StatementDocumentDateDto(30, 11, null), -50m, -20m, null),
            [new StatementDocumentItemDto(new StatementDocumentDateDto(10, 11, null), "  TARIFA   PACOTE ", -30m,
                TransactionType.Income, null, null, null)],
            []);

        // Act
        var read = StatementImportProcessingService.BuildRead(analysis, Today, null);

        // Assert
        Assert.Equal(new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc), read.Statement.PeriodStart);
        Assert.Equal(new DateTime(2026, 11, 30, 0, 0, 0, DateTimeKind.Utc), read.Statement.PeriodEnd);
        var item = Assert.Single(read.Items);
        Assert.Equal("TARIFA PACOTE", item.Description);
        Assert.Equal(30m, item.Amount);
        // −50 + 30 = −20: saldos negativos (cheque especial) também conferem
        Assert.True(read.Balance.IsApplicable);
        Assert.True(read.Balance.Matches);
    }
}
