using Microsoft.Extensions.Logging;
using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.DTOs.Response;
using MoneyManager.Application.Services;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Exceptions;
using MoneyManager.Domain.Interfaces;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace MoneyManager.Tests.Application.Services;

public class AccountStatementImportConfirmTests
{
    private const string UserId = "user-1";
    private const string AccountId = "64b7f0c2a1b2c3d4e5f60718";
    private const string ImportId = "64b7f0c2a1b2c3d4e5f60799";
    private const int JobVersion = 3;

    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly IRepository<Account> _accounts = Substitute.For<IRepository<Account>>();
    private readonly IRepository<Category> _categories = Substitute.For<IRepository<Category>>();
    private readonly ITransactionRepository _transactionRepository = Substitute.For<ITransactionRepository>();
    private readonly IAccountStatementImportRepository _imports = Substitute.For<IAccountStatementImportRepository>();
    private readonly IAccountStatementImportEligibilityService _eligibility = Substitute.For<IAccountStatementImportEligibilityService>();
    private readonly ITransactionService _transactions = Substitute.For<ITransactionService>();
    // 03/12/2026 12h em Brasília
    private readonly FixedTimeProvider _time = new(new DateTimeOffset(2026, 12, 3, 15, 0, 0, TimeSpan.Zero));
    private readonly AccountStatementImportService _service;

    private readonly Account _account = new() { Id = AccountId, UserId = UserId, Name = "Nubank", Type = AccountType.Checking, Balance = 1000m };
    private readonly List<Transaction> _inPeriod = [];
    private readonly List<Transaction> _byFingerprint = [];
    private readonly List<Category> _userCategories =
    [
        new() { Id = "cat-food", UserId = UserId, Type = CategoryType.Expense },
        new() { Id = "cat-salary", UserId = UserId, Type = CategoryType.Income },
        new() { Id = "cat-deleted", UserId = UserId, Type = CategoryType.Expense, IsDeleted = true }
    ];

    private readonly AccountStatementImport _job;
    private readonly List<CreateTransactionRequestDto> _created = [];

    public AccountStatementImportConfirmTests()
    {
        _unitOfWork.Accounts.Returns(_accounts);
        _unitOfWork.Categories.Returns(_categories);
        _unitOfWork.Transactions.Returns(_transactionRepository);
        _unitOfWork.AccountStatementImports.Returns(_imports);

        _accounts.GetByIdAsync(AccountId).Returns(_account);
        _categories.GetByUserIdAsync(UserId).Returns(_ => _userCategories);
        _transactionRepository.GetByAccountInPeriodAsync(UserId, AccountId, Arg.Any<DateTime>(), Arg.Any<DateTime?>())
            .Returns(_ => _inPeriod);
        _transactionRepository.GetByImportFingerprintsAsync(UserId, AccountId, Arg.Any<IEnumerable<string>>())
            .Returns(_ => _byFingerprint);
        _imports.GetConfirmedOverlappingAsync(UserId, AccountId, Arg.Any<DateTime>(), Arg.Any<DateTime>())
            .Returns(Array.Empty<AccountStatementImport>());
        _imports.TryStartConfirmingAsync(UserId, ImportId, JobVersion, Arg.Any<DateTime>()).Returns(true);
        _transactions.CreateAsync(UserId, Arg.Do<CreateTransactionRequestDto>(r => _created.Add(r)))
            .Returns(_ => new TransactionResponseDto());

        _job = new AccountStatementImport
        {
            Id = ImportId,
            UserId = UserId,
            AccountId = AccountId,
            Status = StatementImportStatus.AwaitingReview,
            SourceType = StatementImportSourceType.Ofx,
            Version = JobVersion,
            Items =
            [
                Item("a", Date(11, 20), 50m, TransactionType.Expense, "PADARIA CENTRAL", "fp-a"),
                Item("b", Date(11, 25), 1000m, TransactionType.Income, "SALARIO EMPRESA", "fp-b"),
                Item("c", Date(11, 26), 30m, TransactionType.Expense, "FARMACIA", "fp-c")
            ]
        };
        _imports.GetByIdForUserAsync(UserId, ImportId).Returns(_job);

        var review = new StatementImportReviewService(_unitOfWork);
        _service = new AccountStatementImportService(
            _unitOfWork, _eligibility, review, Substitute.For<IOfxStatementReader>(),
            Substitute.For<IImageNormalizationService>(), Substitute.For<ISpreadsheetTextExtractor>(), _transactions, _time,
            Substitute.For<ILogger<AccountStatementImportService>>());
    }

    private static DateTime Date(int month, int day) => new(2026, month, day, 0, 0, 0, DateTimeKind.Utc);

    private static StatementImportItem Item(
        string id, DateTime? date, decimal amount, TransactionType type, string description, string fingerprint) => new()
    {
        Id = id, Date = date, Amount = amount, Type = type, Description = description, Fingerprint = fingerprint
    };

    private static ConfirmStatementImportItemRequestDto Edit(StatementImportItem item, string? categoryId = null) => new()
    {
        Id = item.Id,
        Date = item.Date,
        Description = item.Description,
        Amount = item.Amount,
        Type = item.Type.ToString(),
        CategoryId = categoryId
    };

    private ConfirmStatementImportRequestDto Request(params ConfirmStatementImportItemRequestDto[] items) => new() { Items = [.. items] };

    private async Task AssertNothingCreatedAsync()
    {
        await _transactions.DidNotReceive().CreateAsync(Arg.Any<string>(), Arg.Any<CreateTransactionRequestDto>());
        await _imports.DidNotReceive().UpdateAsync(Arg.Any<AccountStatementImport>());
    }

    [Fact]
    public async Task ConfirmAsync_HappyPath_ShouldCreateChosenItemsAndMarkConfirmed()
    {
        // Arrange: a e b escolhidos (b com descrição e categoria editadas); c fica de fora
        var editB = Edit(_job.Items[1], "cat-salary");
        editB.Description = "  Salário de novembro ";

        // Act
        var result = await _service.ConfirmAsync(UserId, ImportId, Request(Edit(_job.Items[0], "cat-food"), editB));

        // Assert
        Assert.Equal(2, _created.Count);
        Assert.All(_created, r =>
        {
            Assert.Equal(AccountId, r.AccountId);
            Assert.Equal("statement_import", r.Source);
            Assert.Equal(TransactionStatus.Completed, r.Status);
            Assert.Equal(ImportId, r.StatementImportId);
        });
        Assert.Equal(["fp-a", "fp-b"], _created.Select(r => r.ImportFingerprint));
        Assert.Equal([$"statement-import:{ImportId}:a", $"statement-import:{ImportId}:b"], _created.Select(r => r.ClientRequestId));
        Assert.Equal([TransactionType.Expense, TransactionType.Income], _created.Select(r => r.Type));
        Assert.Equal([50m, 1000m], _created.Select(r => r.Amount));
        Assert.Equal(Date(11, 20), _created[0].Date);
        Assert.Equal(DateTimeKind.Utc, _created[0].Date.Kind);
        Assert.Equal("Salário de novembro", _created[1].Description);
        Assert.Equal(["cat-food", "cat-salary"], _created.Select(r => r.CategoryId));

        Assert.Equal("Confirmed", result.Status);
        Assert.Equal(2, result.Result!.CreatedCount);
        Assert.Equal(0, result.Result.SkippedCount);
        Assert.Equal(950m, result.Result.NetAmount);
        Assert.NotNull(result.ConfirmedAt);
        await _imports.Received(1).TryStartConfirmingAsync(UserId, ImportId, JobVersion, Arg.Any<DateTime>());
        await _imports.Received(1).UpdateAsync(Arg.Is<AccountStatementImport>(j =>
            j.Status == StatementImportStatus.Confirmed && j.Result!.CreatedCount == 2
            && j.Items.Single(i => i.Id == "b").Description == "Salário de novembro"));
    }

    [Fact]
    public async Task ConfirmAsync_ShouldStartConfirmingBeforeCreatingTransactions()
    {
        // Act
        await _service.ConfirmAsync(UserId, ImportId, Request(Edit(_job.Items[0])));

        // Assert
        Received.InOrder(() =>
        {
            _imports.TryStartConfirmingAsync(UserId, ImportId, JobVersion, Arg.Any<DateTime>());
            _transactions.CreateAsync(UserId, Arg.Any<CreateTransactionRequestDto>());
            _imports.UpdateAsync(Arg.Any<AccountStatementImport>());
        });
    }

    [Fact]
    public async Task ConfirmAsync_ItemAlreadyRegisteredNow_ShouldBeSkipped()
    {
        // Arrange: depois da revisão, o usuário cadastrou a padaria à mão
        _inPeriod.Add(new Transaction
        {
            Id = "tx-manual", UserId = UserId, AccountId = AccountId, Type = TransactionType.Expense,
            Amount = 50m, Date = Date(11, 20), Description = "Padaria Central"
        });

        // Act
        var result = await _service.ConfirmAsync(UserId, ImportId, Request(Edit(_job.Items[0]), Edit(_job.Items[1])));

        // Assert
        Assert.Equal(["fp-b"], _created.Select(r => r.ImportFingerprint));
        Assert.Equal(1, result.Result!.CreatedCount);
        Assert.Equal(1, result.Result.SkippedCount);
        Assert.Equal(1000m, result.Result.NetAmount);
    }

    [Fact]
    public async Task ConfirmAsync_ItemAlreadyImported_ShouldBeSkippedEvenIfEdited()
    {
        // Arrange: uma confirmação anterior que falhou no meio já criou o item a
        _byFingerprint.Add(new Transaction
        {
            Id = "tx-imported", UserId = UserId, AccountId = AccountId, Type = TransactionType.Expense,
            Amount = 50m, Date = Date(11, 20), Description = "PADARIA CENTRAL", ImportFingerprint = "fp-a",
            Source = "statement_import"
        });
        var editA = Edit(_job.Items[0]);
        editA.Description = "Padaria do bairro";

        // Act
        var result = await _service.ConfirmAsync(UserId, ImportId, Request(editA));

        // Assert
        Assert.Empty(_created);
        Assert.Equal(0, result.Result!.CreatedCount);
        Assert.Equal(1, result.Result.SkippedCount);
        Assert.Equal("Confirmed", result.Status);
    }

    [Fact]
    public async Task ConfirmAsync_PossibleDuplicateChosenByUser_ShouldBeCreated()
    {
        // Arrange: mesmo valor um dia depois → possível duplicada
        _inPeriod.Add(new Transaction
        {
            Id = "tx-near", UserId = UserId, AccountId = AccountId, Type = TransactionType.Expense,
            Amount = 50m, Date = Date(11, 21), Description = "Padaria Central"
        });

        // Act
        var result = await _service.ConfirmAsync(UserId, ImportId, Request(Edit(_job.Items[0])));

        // Assert
        Assert.Single(_created);
        Assert.Equal(1, result.Result!.CreatedCount);
        Assert.Equal("PossibleDuplicate", result.Items.Single(i => i.Id == "a").MatchStatus);
    }

    [Fact]
    public async Task ConfirmAsync_WithUncorrectedBlockingItem_ShouldThrowValidationWithoutCreating()
    {
        // Arrange: data no futuro
        var edit = Edit(_job.Items[0]);
        edit.Date = Date(12, 10);

        // Act & Assert
        var ex = await Assert.ThrowsAsync<StatementImportValidationException>(() =>
            _service.ConfirmAsync(UserId, ImportId, Request(edit, Edit(_job.Items[1]))));
        Assert.Contains(ex.Errors, e => e.Contains("a data não pode ser futura"));
        await AssertNothingCreatedAsync();
        await _imports.DidNotReceive().TryStartConfirmingAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<int>(), Arg.Any<DateTime>());
    }

    [Fact]
    public async Task ConfirmAsync_BlockingItemCorrectedByUser_ShouldBeCreated()
    {
        // Arrange: item lido sem descrição e com valor zero, corrigido na revisão
        _job.Items.Add(Item("d", Date(11, 27), 0m, TransactionType.Expense, "", "fp-d"));
        _job.Items[3].Warnings.AddRange([StatementImportWarningCode.MissingDescription, StatementImportWarningCode.InvalidAmount]);
        var edit = Edit(_job.Items[3]);
        edit.Description = "Estacionamento";
        edit.Amount = 12m;

        // Act
        var result = await _service.ConfirmAsync(UserId, ImportId, Request(edit));

        // Assert
        var created = Assert.Single(_created);
        Assert.Equal("Estacionamento", created.Description);
        Assert.Equal(12m, created.Amount);
        Assert.Equal(-12m, result.Result!.NetAmount);
        Assert.Empty(result.Items.Single(i => i.Id == "d").Warnings);
    }

    [Theory]
    [InlineData("cat-salary", "escolha uma categoria de despesa")]
    [InlineData("cat-deleted", "categoria não encontrada")]
    [InlineData("cat-other-user", "categoria não encontrada")]
    public async Task ConfirmAsync_WithInvalidCategory_ShouldThrowValidation(string categoryId, string expected)
    {
        // Act & Assert
        var ex = await Assert.ThrowsAsync<StatementImportValidationException>(() =>
            _service.ConfirmAsync(UserId, ImportId, Request(Edit(_job.Items[0], categoryId))));
        Assert.Contains(ex.Errors, e => e.Contains(expected));
        await AssertNothingCreatedAsync();
    }

    [Fact]
    public async Task ConfirmAsync_ChangingDirection_ShouldRequireCategoryOfNewType()
    {
        // Arrange: a despesa virou receita, mas a categoria ainda é de despesa
        var edit = Edit(_job.Items[0], "cat-food");
        edit.Type = "Income";

        // Act & Assert
        var ex = await Assert.ThrowsAsync<StatementImportValidationException>(() =>
            _service.ConfirmAsync(UserId, ImportId, Request(edit)));
        Assert.Contains(ex.Errors, e => e.Contains("escolha uma categoria de receita"));
    }

    [Fact]
    public async Task ConfirmAsync_WithItemFromAnotherImport_ShouldThrowValidation()
    {
        // Arrange
        var edit = Edit(_job.Items[0]);
        edit.Id = "nao-existe";

        // Act & Assert
        await Assert.ThrowsAsync<StatementImportValidationException>(() => _service.ConfirmAsync(UserId, ImportId, Request(edit)));
        await AssertNothingCreatedAsync();
    }

    [Theory]
    [InlineData(StatementImportStatus.Confirming)]
    [InlineData(StatementImportStatus.Confirmed)]
    [InlineData(StatementImportStatus.Failed)]
    [InlineData(StatementImportStatus.Queued)]
    public async Task ConfirmAsync_WhenNotAwaitingReview_ShouldThrowConflict(StatementImportStatus status)
    {
        // Arrange
        _job.Status = status;

        // Act & Assert
        var ex = await Assert.ThrowsAsync<StatementImportConflictException>(() =>
            _service.ConfirmAsync(UserId, ImportId, Request(Edit(_job.Items[0]))));
        Assert.Equal(AccountStatementImportService.NotAwaitingReviewMessage, ex.Message);
        await AssertNothingCreatedAsync();
    }

    [Fact]
    public async Task ConfirmAsync_WhenAnotherConfirmationWonTheSwap_ShouldThrowConflictWithoutCreating()
    {
        // Arrange: duplo clique — a outra requisição já trocou o job para Confirming
        _imports.TryStartConfirmingAsync(UserId, ImportId, JobVersion, Arg.Any<DateTime>()).Returns(false);

        // Act & Assert
        await Assert.ThrowsAsync<StatementImportConflictException>(() =>
            _service.ConfirmAsync(UserId, ImportId, Request(Edit(_job.Items[0]))));
        await AssertNothingCreatedAsync();
    }

    [Fact]
    public async Task ConfirmAsync_WhenAccountBecameSynced_ShouldThrowConflictWithoutCreating()
    {
        // Arrange
        _eligibility.IsSyncedByOpenFinanceAsync(UserId, AccountId).Returns(true);

        // Act & Assert
        var ex = await Assert.ThrowsAsync<StatementImportConflictException>(() =>
            _service.ConfirmAsync(UserId, ImportId, Request(Edit(_job.Items[0]))));
        Assert.Equal(AccountStatementImportEligibilityService.SyncedAccountMessage, ex.Message);
        await AssertNothingCreatedAsync();
        await _imports.DidNotReceive().TryStartConfirmingAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<int>(), Arg.Any<DateTime>());
    }

    [Fact]
    public async Task ConfirmAsync_WhenAccountWasDeleted_ShouldThrowNotFound()
    {
        // Arrange
        _account.IsDeleted = true;

        // Act & Assert
        await Assert.ThrowsAsync<KeyNotFoundException>(() => _service.ConfirmAsync(UserId, ImportId, Request(Edit(_job.Items[0]))));
        await AssertNothingCreatedAsync();
    }

    [Fact]
    public async Task ConfirmAsync_WhenImportIsNotFromUser_ShouldThrowNotFound()
    {
        // Act & Assert
        await Assert.ThrowsAsync<KeyNotFoundException>(() =>
            _service.ConfirmAsync(UserId, "64b7f0c2a1b2c3d4e5f60700", Request(Edit(_job.Items[0]))));
    }

    [Fact]
    public async Task ConfirmAsync_WhenCreationFailsInTheMiddle_ShouldRevertToReviewWithOriginalItems()
    {
        // Arrange: o segundo cadastro falha
        var calls = 0;
        _transactions.CreateAsync(UserId, Arg.Any<CreateTransactionRequestDto>())
            .Returns(_ => ++calls == 2
                ? throw new InvalidOperationException("falha")
                : Task.FromResult(new TransactionResponseDto()));
        var editA = Edit(_job.Items[0]);
        editA.Description = "Padaria editada";
        AccountStatementImport? reverted = null;
        await _imports.UpdateAsync(Arg.Do<AccountStatementImport>(j => reverted = j));

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.ConfirmAsync(UserId, ImportId, Request(editA, Edit(_job.Items[1]))));
        await _imports.Received(1).UpdateAsync(Arg.Any<AccountStatementImport>());
        Assert.NotNull(reverted);
        Assert.Equal(StatementImportStatus.AwaitingReview, reverted!.Status);
        Assert.Null(reverted.Result);
        Assert.Null(reverted.ConfirmedAt);
        Assert.Equal("PADARIA CENTRAL", reverted.Items[0].Description);
        // A versão acompanha a troca atômica (+1) para a gravação não dar conflito
        Assert.Equal(JobVersion + 1, reverted.Version);
    }
}
