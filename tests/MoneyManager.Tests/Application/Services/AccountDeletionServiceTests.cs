using Microsoft.Extensions.Logging;
using MoneyManager.Application.Services;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Interfaces;
using NSubstitute;
using Xunit;

namespace MoneyManager.Tests.Application.Services;

public class AccountDeletionServiceTests
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ILogger<AccountDeletionService> _logger;
    private readonly IUserRepository _userRepo;
    private readonly IBankConnectionRepository _bankConnectionRepo;
    private readonly IRepository<RecurringTransaction> _recurringRepo;
    private readonly ICreditCardInvoiceImportFileRepository _invoiceImportFileRepo;
    private readonly ICreditCardInvoiceImportRepository _invoiceImportRepo;
    private readonly ITransactionRepository _transactionRepo;
    private readonly ICreditCardTransactionRepository _creditCardTransactionRepo;
    private readonly ICreditCardInvoiceRepository _creditCardInvoiceRepo;
    private readonly IRepository<Account> _accountRepo;
    private readonly ICreditCardRepository _creditCardRepo;
    private readonly IRepository<Category> _categoryRepo;
    private readonly IRepository<Budget> _budgetRepo;
    private readonly IRepository<UserSettings> _userSettingsRepo;
    private readonly IFinancialHealthSettingsRepository _financialHealthRepo;
    private readonly IPatrimonyBucketRepository _patrimonyBucketRepo;
    private readonly IMonthlySnapshotRepository _monthlySnapshotRepo;
    private readonly ISubscriptionRepository _subscriptionRepo;
    private readonly IRepository<UserReport> _userReportRepo;
    private readonly AccountDeletionService _service;

    // Repositórios na ordem de exclusão esperada (definição 008), com o nome da coleção
    private readonly IReadOnlyList<(string CollectionName, object Repository)> _repositoriesInDeletionOrder;

    private const string UserId = "user-abc";
    private const string Password = "senha123";

    public AccountDeletionServiceTests()
    {
        _unitOfWork = Substitute.For<IUnitOfWork>();
        _logger = Substitute.For<ILogger<AccountDeletionService>>();
        _userRepo = Substitute.For<IUserRepository>();
        _bankConnectionRepo = Substitute.For<IBankConnectionRepository>();
        _recurringRepo = Substitute.For<IRepository<RecurringTransaction>>();
        _invoiceImportFileRepo = Substitute.For<ICreditCardInvoiceImportFileRepository>();
        _invoiceImportRepo = Substitute.For<ICreditCardInvoiceImportRepository>();
        _transactionRepo = Substitute.For<ITransactionRepository>();
        _creditCardTransactionRepo = Substitute.For<ICreditCardTransactionRepository>();
        _creditCardInvoiceRepo = Substitute.For<ICreditCardInvoiceRepository>();
        _accountRepo = Substitute.For<IRepository<Account>>();
        _creditCardRepo = Substitute.For<ICreditCardRepository>();
        _categoryRepo = Substitute.For<IRepository<Category>>();
        _budgetRepo = Substitute.For<IRepository<Budget>>();
        _userSettingsRepo = Substitute.For<IRepository<UserSettings>>();
        _financialHealthRepo = Substitute.For<IFinancialHealthSettingsRepository>();
        _patrimonyBucketRepo = Substitute.For<IPatrimonyBucketRepository>();
        _monthlySnapshotRepo = Substitute.For<IMonthlySnapshotRepository>();
        _subscriptionRepo = Substitute.For<ISubscriptionRepository>();
        _userReportRepo = Substitute.For<IRepository<UserReport>>();

        _unitOfWork.Users.Returns(_userRepo);
        _unitOfWork.BankConnections.Returns(_bankConnectionRepo);
        _unitOfWork.RecurringTransactions.Returns(_recurringRepo);
        _unitOfWork.CreditCardInvoiceImportFiles.Returns(_invoiceImportFileRepo);
        _unitOfWork.CreditCardInvoiceImports.Returns(_invoiceImportRepo);
        _unitOfWork.Transactions.Returns(_transactionRepo);
        _unitOfWork.CreditCardTransactions.Returns(_creditCardTransactionRepo);
        _unitOfWork.CreditCardInvoices.Returns(_creditCardInvoiceRepo);
        _unitOfWork.Accounts.Returns(_accountRepo);
        _unitOfWork.CreditCards.Returns(_creditCardRepo);
        _unitOfWork.Categories.Returns(_categoryRepo);
        _unitOfWork.Budgets.Returns(_budgetRepo);
        _unitOfWork.UserSettings.Returns(_userSettingsRepo);
        _unitOfWork.FinancialHealthSettings.Returns(_financialHealthRepo);
        _unitOfWork.PatrimonyBuckets.Returns(_patrimonyBucketRepo);
        _unitOfWork.MonthlySnapshots.Returns(_monthlySnapshotRepo);
        _unitOfWork.Subscriptions.Returns(_subscriptionRepo);
        _unitOfWork.UserReports.Returns(_userReportRepo);

        _repositoriesInDeletionOrder =
        [
            ("bank_connections", _bankConnectionRepo),
            ("recurring_transactions", _recurringRepo),
            ("credit_card_invoice_import_files", _invoiceImportFileRepo),
            ("credit_card_invoice_imports", _invoiceImportRepo),
            ("transactions", _transactionRepo),
            ("credit_card_transactions", _creditCardTransactionRepo),
            ("credit_card_invoices", _creditCardInvoiceRepo),
            ("accounts", _accountRepo),
            ("credit_cards", _creditCardRepo),
            ("categories", _categoryRepo),
            ("budgets", _budgetRepo),
            ("user_settings", _userSettingsRepo),
            ("financial_health_settings", _financialHealthRepo),
            ("patrimony_buckets", _patrimonyBucketRepo),
            ("monthly_snapshots", _monthlySnapshotRepo),
            ("subscriptions", _subscriptionRepo),
            ("user_reports", _userReportRepo),
        ];

        _service = new AccountDeletionService(_unitOfWork, _logger);
    }

    public static TheoryData<string> AllCollectionNames()
    {
        var data = new TheoryData<string>();
        foreach (var collection in UserDataCollections.All)
        {
            data.Add(collection.CollectionName);
        }
        return data;
    }

    // --- GetUserDataCountAsync ---

    [Fact]
    public async Task GetUserDataCountAsync_ShouldReturnSumOfCountsOfAllCollections()
    {
        // Arrange — valor diferente por coleção (1, 2, ..., 17)
        long expected = 0;
        for (var i = 0; i < _repositoriesInDeletionOrder.Count; i++)
        {
            long count = i + 1;
            expected += count;
            ArrangeCount(_repositoriesInDeletionOrder[i].Repository, count);
        }

        // Act
        var total = await _service.GetUserDataCountAsync(UserId);

        // Assert
        Assert.Equal(17, _repositoriesInDeletionOrder.Count);
        Assert.Equal(expected, total);
        Assert.Equal(153, total);
    }

    [Theory]
    [MemberData(nameof(AllCollectionNames))]
    public async Task GetUserDataCountAsync_ShouldCountEachCollection(string collectionName)
    {
        // Arrange — só a coleção informada tem documentos
        var repository = _repositoriesInDeletionOrder.Single(r => r.CollectionName == collectionName).Repository;
        ArrangeCount(repository, 5);

        // Act
        var total = await _service.GetUserDataCountAsync(UserId);

        // Assert
        Assert.Equal(5, total);
    }

    [Fact]
    public async Task GetUserDataCountAsync_WhenNoData_ShouldReturnZero()
    {
        // Act
        var total = await _service.GetUserDataCountAsync(UserId);

        // Assert
        Assert.Equal(0, total);
    }

    [Fact]
    public async Task GetUserDataCountAsync_ShouldNotLoadDocuments()
    {
        // Act
        await _service.GetUserDataCountAsync(UserId);

        // Assert — a contagem é feita no banco: nenhum GetByUserIdAsync é chamado
        foreach (var (collectionName, repository) in _repositoriesInDeletionOrder)
        {
            Assert.True(
                !repository.ReceivedCalls().Any(c => c.GetMethodInfo().Name == nameof(IRepository<Account>.GetByUserIdAsync)),
                $"A coleção {collectionName} não deveria carregar documentos.");
            Assert.True(
                repository.ReceivedCalls().Count(c => c.GetMethodInfo().Name == nameof(IRepository<Account>.CountByUserIdAsync)) == 1,
                $"A coleção {collectionName} deveria ser contada uma vez.");
        }
        await _userRepo.DidNotReceive().GetByUserIdAsync(Arg.Any<string>());
    }

    [Fact]
    public async Task GetUserDataCountAsync_WhenTotalExceedsIntMaxValue_ShouldReturnIntMaxValue()
    {
        // Arrange
        ArrangeCount(_transactionRepo, int.MaxValue);
        ArrangeCount(_creditCardTransactionRepo, 10);

        // Act
        var total = await _service.GetUserDataCountAsync(UserId);

        // Assert
        Assert.Equal(int.MaxValue, total);
    }

    // --- DeleteUserAccountAsync ---

    [Fact]
    public async Task DeleteUserAccountAsync_WithCorrectPassword_ShouldDeleteAllCollectionsAndUserAndReturnTrue()
    {
        // Arrange
        ArrangeExistingUser();

        // Act
        var result = await _service.DeleteUserAccountAsync(UserId, Password);

        // Assert
        Assert.True(result);
        Assert.Equal(17, _repositoriesInDeletionOrder.Count);
        foreach (var (collectionName, repository) in _repositoriesInDeletionOrder)
        {
            Assert.True(DeleteCalls(repository) == 1, $"A coleção {collectionName} deveria ser apagada uma vez.");
        }
        await _userRepo.Received(1).DeleteAsync(UserId);
        await _unitOfWork.Received(1).SaveChangesAsync();
    }

    [Theory]
    [MemberData(nameof(AllCollectionNames))]
    public async Task DeleteUserAccountAsync_WithCorrectPassword_ShouldDeleteEachCollectionOnce(string collectionName)
    {
        // Arrange
        ArrangeExistingUser();
        var repository = _repositoriesInDeletionOrder.Single(r => r.CollectionName == collectionName).Repository;

        // Act
        await _service.DeleteUserAccountAsync(UserId, Password);

        // Assert
        Assert.Equal(1, DeleteCalls(repository));
    }

    [Fact]
    public async Task DeleteUserAccountAsync_ShouldDeleteCollectionsInDefinedOrderAndUserLast()
    {
        // Arrange
        ArrangeExistingUser();

        // Act
        await _service.DeleteUserAccountAsync(UserId, Password);

        // Assert — origens, lançamentos e faturas, cadastros, preferências e demais; usuário por último
        Received.InOrder(() =>
        {
            _bankConnectionRepo.DeleteManyByUserIdAsync(UserId);
            _recurringRepo.DeleteManyByUserIdAsync(UserId);
            _invoiceImportFileRepo.DeleteManyByUserIdAsync(UserId);
            _invoiceImportRepo.DeleteManyByUserIdAsync(UserId);
            _transactionRepo.DeleteManyByUserIdAsync(UserId);
            _creditCardTransactionRepo.DeleteManyByUserIdAsync(UserId);
            _creditCardInvoiceRepo.DeleteManyByUserIdAsync(UserId);
            _accountRepo.DeleteManyByUserIdAsync(UserId);
            _creditCardRepo.DeleteManyByUserIdAsync(UserId);
            _categoryRepo.DeleteManyByUserIdAsync(UserId);
            _budgetRepo.DeleteManyByUserIdAsync(UserId);
            _userSettingsRepo.DeleteManyByUserIdAsync(UserId);
            _financialHealthRepo.DeleteManyByUserIdAsync(UserId);
            _patrimonyBucketRepo.DeleteManyByUserIdAsync(UserId);
            _monthlySnapshotRepo.DeleteManyByUserIdAsync(UserId);
            _subscriptionRepo.DeleteManyByUserIdAsync(UserId);
            _userReportRepo.DeleteManyByUserIdAsync(UserId);
            _userRepo.DeleteAsync(UserId);
        });
    }

    [Fact]
    public async Task DeleteUserAccountAsync_WhenCollectionDeletionFails_ShouldStopAndKeepUser()
    {
        // Arrange — falha ao apagar a 5ª coleção (transactions)
        ArrangeExistingUser();
        _transactionRepo.DeleteManyByUserIdAsync(UserId)
            .Returns(Task.FromException(new InvalidOperationException("falha simulada")));

        // Act
        var ex = await Assert.ThrowsAsync<Exception>(() => _service.DeleteUserAccountAsync(UserId, Password));

        // Assert
        Assert.Equal("Erro ao deletar conta. Por favor, tente novamente.", ex.Message);
        var failedIndex = IndexOf("transactions");
        for (var i = 0; i < _repositoriesInDeletionOrder.Count; i++)
        {
            var (collectionName, repository) = _repositoriesInDeletionOrder[i];
            var expectedCalls = i <= failedIndex ? 1 : 0;
            Assert.True(
                DeleteCalls(repository) == expectedCalls,
                $"A coleção {collectionName} deveria ter {expectedCalls} chamada(s) de exclusão.");
        }
        await _userRepo.DidNotReceive().DeleteAsync(Arg.Any<string>());
    }

    [Fact]
    public async Task DeleteUserAccountAsync_RetryAfterFailure_ShouldCompleteDeletion()
    {
        // Arrange — primeira tentativa falha no meio da lista
        ArrangeExistingUser();
        _transactionRepo.DeleteManyByUserIdAsync(UserId)
            .Returns(Task.FromException(new InvalidOperationException("falha simulada")), Task.CompletedTask);
        await Assert.ThrowsAsync<Exception>(() => _service.DeleteUserAccountAsync(UserId, Password));

        // Act — nova tentativa percorre a lista de novo (apagar coleção já vazia não falha)
        var result = await _service.DeleteUserAccountAsync(UserId, Password);

        // Assert
        Assert.True(result);
        foreach (var (collectionName, repository) in _repositoriesInDeletionOrder)
        {
            var expectedCalls = IndexOf(collectionName) <= IndexOf("transactions") ? 2 : 1;
            Assert.True(
                DeleteCalls(repository) == expectedCalls,
                $"A coleção {collectionName} deveria ter {expectedCalls} chamada(s) de exclusão.");
        }
        await _userRepo.Received(1).DeleteAsync(UserId);
    }

    [Fact]
    public async Task DeleteUserAccountAsync_WhenUserHasNoCardSubscriptionOrBankConnection_ShouldComplete()
    {
        // Arrange — repositórios sem dados: a assinatura não existe
        ArrangeExistingUser();
        _subscriptionRepo.GetByUserIdAsync(UserId).Returns((Subscription?)null);

        // Act
        var result = await _service.DeleteUserAccountAsync(UserId, Password);

        // Assert
        Assert.True(result);
        await _userRepo.Received(1).DeleteAsync(UserId);
        Assert.Equal(0, WarningLogCount());
    }

    [Fact]
    public async Task DeleteUserAccountAsync_WhenUserNotFound_ShouldThrowKeyNotFoundExceptionAndDeleteNothing()
    {
        // Arrange
        _userRepo.GetByIdAsync(UserId).Returns((User?)null);

        // Act & Assert
        await Assert.ThrowsAsync<KeyNotFoundException>(
            () => _service.DeleteUserAccountAsync(UserId, "qualquer-senha"));
        AssertNothingDeleted();
    }

    [Fact]
    public async Task DeleteUserAccountAsync_WithWrongPassword_ShouldThrowUnauthorizedAccessExceptionAndDeleteNothing()
    {
        // Arrange
        ArrangeExistingUser("senha-correta");

        // Act & Assert
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _service.DeleteUserAccountAsync(UserId, "senha-errada"));
        AssertNothingDeleted();
    }

    [Fact]
    public async Task DeleteUserAccountAsync_WithExternalSubscription_ShouldLogWarningWithUserIdOnly()
    {
        // Arrange
        ArrangeExistingUser();
        _subscriptionRepo.GetByUserIdAsync(UserId).Returns(new Subscription
        {
            UserId = UserId,
            ExternalSubscriptionId = "efi-sub-123",
        });

        // Act
        var result = await _service.DeleteUserAccountAsync(UserId, Password);

        // Assert
        Assert.True(result);
        Assert.Equal(1, _subscriptionRepo.ReceivedCalls().Count(c =>
            c.GetMethodInfo().Name == nameof(IRepository<Subscription>.DeleteManyByUserIdAsync)));
        var warning = Assert.Single(WarningLogs());
        var message = warning.GetArguments()[2]!.ToString()!;
        Assert.Contains(UserId, message);
        Assert.DoesNotContain("efi-sub-123", message);
    }

    [Fact]
    public async Task DeleteUserAccountAsync_WithSubscriptionWithoutExternalId_ShouldNotLogWarning()
    {
        // Arrange
        ArrangeExistingUser();
        _subscriptionRepo.GetByUserIdAsync(UserId).Returns(new Subscription { UserId = UserId });

        // Act
        await _service.DeleteUserAccountAsync(UserId, Password);

        // Assert
        Assert.Equal(0, WarningLogCount());
    }

    private static void ArrangeCount(object repository, long count)
    {
        // Cada repositório implementa IRepository<T> para a sua entidade; a configuração é feita por reflexão
        var repositoryInterface = repository.GetType().GetInterfaces()
            .First(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IRepository<>));
        var countTask = (Task<long>)repositoryInterface.GetMethod(nameof(IRepository<Account>.CountByUserIdAsync))!
            .Invoke(repository, [UserId])!;
        countTask.Returns(Task.FromResult(count));
    }

    private void ArrangeExistingUser(string password = Password)
    {
        var user = new User { Id = UserId, PasswordHash = BCrypt.Net.BCrypt.HashPassword(password) };
        _userRepo.GetByIdAsync(UserId).Returns(user);
    }

    private void AssertNothingDeleted()
    {
        foreach (var (collectionName, repository) in _repositoriesInDeletionOrder)
        {
            Assert.True(DeleteCalls(repository) == 0, $"A coleção {collectionName} não deveria ser apagada.");
        }
        _userRepo.DidNotReceive().DeleteAsync(Arg.Any<string>());
    }

    private int IndexOf(string collectionName)
        => _repositoriesInDeletionOrder.ToList().FindIndex(r => r.CollectionName == collectionName);

    private static int DeleteCalls(object repository)
        => repository.ReceivedCalls().Count(c =>
            c.GetMethodInfo().Name == nameof(IRepository<Account>.DeleteManyByUserIdAsync)
            && (string?)c.GetArguments()[0] == UserId);

    private IEnumerable<NSubstitute.Core.ICall> WarningLogs()
        => _logger.ReceivedCalls().Where(c =>
            c.GetMethodInfo().Name == nameof(ILogger.Log)
            && c.GetArguments()[0] is LogLevel.Warning);

    private int WarningLogCount() => WarningLogs().Count();
}
