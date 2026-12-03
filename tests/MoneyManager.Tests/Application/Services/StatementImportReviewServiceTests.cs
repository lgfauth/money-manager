using MoneyManager.Application.Services;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Interfaces;
using NSubstitute;
using Xunit;

namespace MoneyManager.Tests.Application.Services;

public class StatementImportReviewServiceTests
{
    private const string UserId = "user-1";
    private const string AccountId = "account-1";
    private static readonly DateOnly Today = new(2026, 12, 3);

    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly ITransactionRepository _transactions = Substitute.For<ITransactionRepository>();
    private readonly IAccountStatementImportRepository _imports = Substitute.For<IAccountStatementImportRepository>();
    private readonly StatementImportReviewService _service;

    private readonly List<Transaction> _inPeriod = [];
    private readonly List<Transaction> _byFingerprint = [];

    public StatementImportReviewServiceTests()
    {
        _unitOfWork.Transactions.Returns(_transactions);
        _unitOfWork.AccountStatementImports.Returns(_imports);
        _transactions.GetByAccountInPeriodAsync(UserId, AccountId, Arg.Any<DateTime>(), Arg.Any<DateTime?>())
            .Returns(_ => _inPeriod);
        _transactions.GetByImportFingerprintsAsync(UserId, AccountId, Arg.Any<IEnumerable<string>>())
            .Returns(_ => _byFingerprint);
        _imports.GetConfirmedOverlappingAsync(UserId, AccountId, Arg.Any<DateTime>(), Arg.Any<DateTime>())
            .Returns(Array.Empty<AccountStatementImport>());

        _service = new StatementImportReviewService(_unitOfWork);
    }

    private static DateTime Date(int year, int month, int day) => new(year, month, day, 0, 0, 0, DateTimeKind.Utc);

    private static StatementImportItem Item(DateTime? date, decimal amount = 10m, string description = "PADARIA") =>
        new() { Date = date, Amount = amount, Description = description, Type = TransactionType.Expense };

    private static AccountStatementImport Job(params StatementImportItem[] items) =>
        new() { UserId = UserId, AccountId = AccountId, Status = StatementImportStatus.AwaitingReview, Items = [.. items] };

    // --- Regras de item ---

    [Fact]
    public void ValidateItem_Exactly93DaysAgo_ShouldBeAccepted()
    {
        // Arrange
        var item = Item(Date(2026, 12, 3).AddDays(-93));

        // Act & Assert
        Assert.Empty(_service.ValidateItem(item, Today));
    }

    [Fact]
    public void ValidateItem_94DaysAgo_ShouldBeOutOfAllowedPeriod()
    {
        // Arrange
        var item = Item(Date(2026, 12, 3).AddDays(-94));

        // Act & Assert
        Assert.Equal([StatementImportWarningCode.OutOfAllowedPeriod], _service.ValidateItem(item, Today));
    }

    [Fact]
    public void ValidateItem_Today_ShouldBeAcceptedAndTomorrowShouldBeFuture()
    {
        // Act & Assert
        Assert.Empty(_service.ValidateItem(Item(Date(2026, 12, 3)), Today));
        Assert.Equal([StatementImportWarningCode.FutureDate], _service.ValidateItem(Item(Date(2026, 12, 4)), Today));
    }

    [Fact]
    public void ValidateItem_MissingDateDescriptionAndAmount_ShouldReportEach()
    {
        // Arrange
        var item = Item(null, amount: 0m, description: " ");

        // Act
        var codes = _service.ValidateItem(item, Today);

        // Assert
        Assert.Equal(
            [StatementImportWarningCode.MissingDate, StatementImportWarningCode.MissingDescription, StatementImportWarningCode.InvalidAmount],
            codes);
        Assert.All(codes, c => Assert.True(StatementImportReviewService.IsBlocking(c)));
    }

    // --- ApplyAsync ---

    [Fact]
    public async Task ApplyAsync_BlockedItems_ShouldComeUnselected()
    {
        // Arrange
        var future = Item(Date(2026, 12, 10));
        var old = Item(Date(2026, 8, 1));
        var valid = Item(Date(2026, 11, 20));
        var job = Job(future, old, valid);

        // Act
        await _service.ApplyAsync(job, Today);

        // Assert
        Assert.False(future.IsSelectedByDefault);
        Assert.False(old.IsSelectedByDefault);
        Assert.True(valid.IsSelectedByDefault);
        Assert.All(job.Items, i => Assert.NotNull(i.Fingerprint));
    }

    [Fact]
    public async Task ApplyAsync_AlreadyRegisteredAndPossibleDuplicate_ShouldComeUnselected()
    {
        // Arrange
        var registered = Item(Date(2026, 11, 20), 45m, "PADARIA SAO JOAO");
        var duplicate = Item(Date(2026, 11, 21), 99m, "PIX ENVIADO");
        _inPeriod.Add(new Transaction { UserId = UserId, AccountId = AccountId, Type = TransactionType.Expense, Amount = 45m, Date = Date(2026, 11, 20), Description = "Padaria" });
        _inPeriod.Add(new Transaction { UserId = UserId, AccountId = AccountId, Type = TransactionType.Expense, Amount = 99m, Date = Date(2026, 11, 20), Description = "Presente" });
        var job = Job(registered, duplicate);

        // Act
        await _service.ApplyAsync(job, Today);

        // Assert
        Assert.Equal(StatementImportMatchStatus.AlreadyRegistered, registered.MatchStatus);
        Assert.True(StatementImportReviewService.IsReadOnly(registered));
        Assert.False(registered.IsSelectedByDefault);
        Assert.Equal(StatementImportMatchStatus.PossibleDuplicate, duplicate.MatchStatus);
        Assert.False(StatementImportReviewService.IsReadOnly(duplicate));
        Assert.False(duplicate.IsSelectedByDefault);
    }

    [Fact]
    public async Task ApplyAsync_ShouldQueryAccountTransactionsAroundItemDates()
    {
        // Arrange
        var job = Job(Item(Date(2026, 11, 5)), Item(Date(2026, 11, 25)), Item(null));

        // Act
        await _service.ApplyAsync(job, Today);

        // Assert — menor e maior data dos itens, com 1 dia de folga
        await _transactions.Received(1).GetByAccountInPeriodAsync(UserId, AccountId, Date(2026, 11, 4), Date(2026, 11, 26));
    }

    [Fact]
    public async Task ApplyAsync_FingerprintFoundOutsideThePeriod_ShouldBeAlreadyImported()
    {
        // Arrange
        var item = Item(Date(2026, 11, 5));
        item.BankTransactionId = "FIT-1";
        var job = Job(item);
        var probe = new StatementImportItem { BankTransactionId = "FIT-1" };
        StatementImportMatcher.AssignFingerprints(AccountId, [probe]);
        _byFingerprint.Add(new Transaction
        {
            UserId = UserId, AccountId = AccountId, Type = TransactionType.Expense, Amount = 10m,
            Date = Date(2026, 10, 1), Description = "Padaria", ImportFingerprint = probe.Fingerprint
        });

        // Act
        await _service.ApplyAsync(job, Today);

        // Assert
        Assert.Equal(StatementImportMatchStatus.AlreadyImported, item.MatchStatus);
        Assert.False(item.IsSelectedByDefault);
    }

    [Fact]
    public async Task ApplyAsync_Twice_ShouldNotAccumulateWarningsAndShouldKeepReadingCodes()
    {
        // Arrange
        var item = Item(Date(2026, 8, 1));
        item.Warnings.Add(StatementImportWarningCode.LowConfidence);
        var job = Job(item);

        // Act
        await _service.ApplyAsync(job, Today);
        await _service.ApplyAsync(job, Today);

        // Assert
        Assert.Equal([StatementImportWarningCode.OutOfAllowedPeriod, StatementImportWarningCode.LowConfidence], item.Warnings);
    }

    [Fact]
    public async Task ApplyAsync_AfterUserFixesTheDate_ShouldUnblockTheItem()
    {
        // Arrange
        var item = Item(Date(2026, 12, 10));
        var job = Job(item);
        await _service.ApplyAsync(job, Today);

        // Act
        item.Date = Date(2026, 12, 1);
        await _service.ApplyAsync(job, Today);

        // Assert
        Assert.Empty(item.Warnings);
        Assert.True(item.IsSelectedByDefault);
    }

    [Fact]
    public async Task ApplyAsync_WithConfirmedOverlappingImport_ShouldAddInformativeWarningOnce()
    {
        // Arrange
        var job = Job(Item(Date(2026, 11, 5)));
        job.Statement = new StatementImportDocumentInfo { PeriodStart = Date(2026, 11, 1), PeriodEnd = Date(2026, 11, 30) };
        var previous = new AccountStatementImport
        {
            UserId = UserId, AccountId = AccountId, Status = StatementImportStatus.Confirmed,
            ConfirmedAt = new DateTime(2026, 11, 15, 14, 0, 0, DateTimeKind.Utc)
        };
        _imports.GetConfirmedOverlappingAsync(UserId, AccountId, Date(2026, 11, 1), Date(2026, 11, 30))
            .Returns([previous]);

        // Act
        await _service.ApplyAsync(job, Today);
        await _service.ApplyAsync(job, Today);

        // Assert
        var warning = Assert.Single(job.Warnings);
        Assert.Equal(StatementImportWarningCode.PeriodAlreadyImported, warning.Code);
        Assert.False(warning.IsBlocking);
        Assert.Contains("15/11/2026", warning.Message);
    }

    [Fact]
    public async Task ApplyAsync_WithoutStatementPeriod_ShouldUseItemDatesForOverlapAndIgnoreItself()
    {
        // Arrange
        var job = Job(Item(Date(2026, 11, 5)), Item(Date(2026, 11, 9)));
        job.Status = StatementImportStatus.Confirmed;
        _imports.GetConfirmedOverlappingAsync(UserId, AccountId, Date(2026, 11, 5), Date(2026, 11, 9))
            .Returns([job]);

        // Act
        await _service.ApplyAsync(job, Today);

        // Assert
        Assert.Empty(job.Warnings);
        await _imports.Received(1).GetConfirmedOverlappingAsync(UserId, AccountId, Date(2026, 11, 5), Date(2026, 11, 9));
    }

    // --- Saldo na data do extrato ---

    [Fact]
    public async Task GetAccountBalanceAtStatementDateAsync_ShouldRemoveEffectOfLaterTransactions()
    {
        // Arrange
        var account = new Account { Id = AccountId, UserId = UserId, Balance = 1000m };
        var job = Job();
        job.Statement = new StatementImportDocumentInfo { ClosingBalance = 900m, ClosingBalanceDate = Date(2026, 11, 30) };
        _inPeriod.Add(new Transaction { UserId = UserId, AccountId = AccountId, Type = TransactionType.Income, Amount = 300m, Date = Date(2026, 12, 1) });
        _inPeriod.Add(new Transaction { UserId = UserId, AccountId = AccountId, Type = TransactionType.Expense, Amount = 50m, Date = Date(2026, 12, 2) });
        _inPeriod.Add(new Transaction { UserId = UserId, AccountId = "account-2", ToAccountId = AccountId, Type = TransactionType.Transfer, Amount = 20m, Date = Date(2026, 12, 2) });

        // Act
        var balance = await _service.GetAccountBalanceAtStatementDateAsync(job, account);

        // Assert — 1000 − (300 − 50 + 20)
        Assert.Equal(730m, balance);
        await _transactions.Received(1).GetByAccountInPeriodAsync(UserId, AccountId, Date(2026, 12, 1), null);
    }

    [Fact]
    public async Task GetAccountBalanceAtStatementDateAsync_WithoutBalanceDate_ShouldUsePeriodEnd()
    {
        // Arrange
        var account = new Account { Id = AccountId, UserId = UserId, Balance = 500m };
        var job = Job();
        job.Statement = new StatementImportDocumentInfo { ClosingBalance = 500m, PeriodEnd = Date(2026, 11, 30) };

        // Act
        var balance = await _service.GetAccountBalanceAtStatementDateAsync(job, account);

        // Assert
        Assert.Equal(500m, balance);
        await _transactions.Received(1).GetByAccountInPeriodAsync(UserId, AccountId, Date(2026, 12, 1), null);
    }

    [Fact]
    public async Task GetAccountBalanceAtStatementDateAsync_WithoutClosingBalance_ShouldReturnNull()
    {
        // Arrange
        var account = new Account { Id = AccountId, UserId = UserId, Balance = 500m };
        var job = Job();
        job.Statement = new StatementImportDocumentInfo { PeriodEnd = Date(2026, 11, 30) };

        // Act
        var balance = await _service.GetAccountBalanceAtStatementDateAsync(job, account);

        // Assert
        Assert.Null(balance);
        await _transactions.DidNotReceiveWithAnyArgs().GetByAccountInPeriodAsync(default!, default!, default, default);
    }
}
