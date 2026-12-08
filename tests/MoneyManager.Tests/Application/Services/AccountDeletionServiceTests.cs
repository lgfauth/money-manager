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
    private readonly IAccountStatementImportFileRepository _statementImportFileRepo;
    private readonly IAccountStatementImportRepository _statementImportRepo;
    private readonly ITransactionRepository _transactionRepo;
    private readonly ICreditCardTransactionRepository _creditCardTransactionRepo;
    private readonly ICreditCardInvoiceRepository _creditCardInvoiceRepo;
    private readonly IRepository<Account> _accountRepo;
    private readonly ICreditCardRepository _creditCardRepo;
    private readonly IRepository<Category> _categoryRepo;
    private readonly IRepository<Budget> _budgetRepo;
    private readonly IUserSettingsRepository _userSettingsRepo;
    private readonly IFinancialHealthSettingsRepository _financialHealthRepo;
    private readonly IPatrimonyBucketRepository _patrimonyBucketRepo;
    private readonly IMonthlySnapshotRepository _monthlySnapshotRepo;
    private readonly ISubscriptionRepository _subscriptionRepo;
    private readonly IRepository<UserReport> _userReportRepo;
    private readonly IUserPresenceRepository _userPresenceRepo;
    private readonly IEmailOutboxRepository _emailOutboxRepo;
    private readonly IUserTokenRepository _userTokenRepo;
    private readonly IUserInactivityNoticeRepository _userInactivityNoticeRepo;
    private readonly IAssistantPendingActionRepository _assistantPendingActionRepo;
    private readonly IAssistantMessageRepository _assistantMessageRepo;
    private readonly IAssistantConversationRepository _assistantConversationRepo;
    private readonly IBankMcpClient _bankMcpClient;
    private readonly IEncryptionService _encryptionService;
    private readonly AccountDeletionService _service;

    // Repositórios na ordem de exclusão esperada (definições 008, 009, 011, 012, 013 e 014), com o nome da coleção
    private readonly IReadOnlyList<(string CollectionName, object Repository)> _repositoriesInDeletionOrder;

    private const string UserId = "user-abc";
    private const string Password = "senha123";
    private const string EncryptedApiKey = "chave-criptografada";
    private const string ApiKey = "chave-banco-mcp-em-claro";
    private const string UserEmail = "pessoa@exemplo.com";
    private const string UserName = "Pessoa Exemplo";

    public AccountDeletionServiceTests()
    {
        _unitOfWork = Substitute.For<IUnitOfWork>();
        _logger = Substitute.For<ILogger<AccountDeletionService>>();
        _userRepo = Substitute.For<IUserRepository>();
        _bankConnectionRepo = Substitute.For<IBankConnectionRepository>();
        _recurringRepo = Substitute.For<IRepository<RecurringTransaction>>();
        _invoiceImportFileRepo = Substitute.For<ICreditCardInvoiceImportFileRepository>();
        _invoiceImportRepo = Substitute.For<ICreditCardInvoiceImportRepository>();
        _statementImportFileRepo = Substitute.For<IAccountStatementImportFileRepository>();
        _statementImportRepo = Substitute.For<IAccountStatementImportRepository>();
        _transactionRepo = Substitute.For<ITransactionRepository>();
        _creditCardTransactionRepo = Substitute.For<ICreditCardTransactionRepository>();
        _creditCardInvoiceRepo = Substitute.For<ICreditCardInvoiceRepository>();
        _accountRepo = Substitute.For<IRepository<Account>>();
        _creditCardRepo = Substitute.For<ICreditCardRepository>();
        _categoryRepo = Substitute.For<IRepository<Category>>();
        _budgetRepo = Substitute.For<IRepository<Budget>>();
        _userSettingsRepo = Substitute.For<IUserSettingsRepository>();
        _financialHealthRepo = Substitute.For<IFinancialHealthSettingsRepository>();
        _patrimonyBucketRepo = Substitute.For<IPatrimonyBucketRepository>();
        _monthlySnapshotRepo = Substitute.For<IMonthlySnapshotRepository>();
        _subscriptionRepo = Substitute.For<ISubscriptionRepository>();
        _userReportRepo = Substitute.For<IRepository<UserReport>>();
        _userPresenceRepo = Substitute.For<IUserPresenceRepository>();
        _emailOutboxRepo = Substitute.For<IEmailOutboxRepository>();
        _userTokenRepo = Substitute.For<IUserTokenRepository>();
        _userInactivityNoticeRepo = Substitute.For<IUserInactivityNoticeRepository>();
        _assistantPendingActionRepo = Substitute.For<IAssistantPendingActionRepository>();
        _assistantMessageRepo = Substitute.For<IAssistantMessageRepository>();
        _assistantConversationRepo = Substitute.For<IAssistantConversationRepository>();

        _unitOfWork.Users.Returns(_userRepo);
        _unitOfWork.BankConnections.Returns(_bankConnectionRepo);
        _unitOfWork.RecurringTransactions.Returns(_recurringRepo);
        _unitOfWork.CreditCardInvoiceImportFiles.Returns(_invoiceImportFileRepo);
        _unitOfWork.CreditCardInvoiceImports.Returns(_invoiceImportRepo);
        _unitOfWork.AccountStatementImportFiles.Returns(_statementImportFileRepo);
        _unitOfWork.AccountStatementImports.Returns(_statementImportRepo);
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
        _unitOfWork.UserPresences.Returns(_userPresenceRepo);
        _unitOfWork.EmailOutbox.Returns(_emailOutboxRepo);
        _unitOfWork.UserTokens.Returns(_userTokenRepo);
        _unitOfWork.UserInactivityNotices.Returns(_userInactivityNoticeRepo);
        _unitOfWork.AssistantPendingActions.Returns(_assistantPendingActionRepo);
        _unitOfWork.AssistantMessages.Returns(_assistantMessageRepo);
        _unitOfWork.AssistantConversations.Returns(_assistantConversationRepo);

        _repositoriesInDeletionOrder =
        [
            ("bank_connections", _bankConnectionRepo),
            ("recurring_transactions", _recurringRepo),
            ("credit_card_invoice_import_files", _invoiceImportFileRepo),
            ("credit_card_invoice_imports", _invoiceImportRepo),
            ("account_statement_import_files", _statementImportFileRepo),
            ("account_statement_imports", _statementImportRepo),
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
            ("user_presences", _userPresenceRepo),
            ("email_outbox", _emailOutboxRepo),
            ("user_tokens", _userTokenRepo),
            ("user_inactivity_notices", _userInactivityNoticeRepo),
            ("assistant_pending_actions", _assistantPendingActionRepo),
            ("assistant_messages", _assistantMessageRepo),
            ("assistant_conversations", _assistantConversationRepo),
        ];

        _bankMcpClient = Substitute.For<IBankMcpClient>();
        _encryptionService = Substitute.For<IEncryptionService>();
        _encryptionService.Decrypt(EncryptedApiKey).Returns(ApiKey);
        _bankConnectionRepo.GetByUserIdAsync(UserId).Returns(Array.Empty<BankConnection>());

        _service = new AccountDeletionService(_unitOfWork, _bankMcpClient, _encryptionService, _logger);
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
        // Arrange — valor diferente por coleção (1, 2, ..., 26)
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
        Assert.Equal(26, _repositoriesInDeletionOrder.Count);
        Assert.Equal(expected, total);
        Assert.Equal(351, total);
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
        Assert.Equal(26, _repositoriesInDeletionOrder.Count);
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
            _userPresenceRepo.DeleteManyByUserIdAsync(UserId);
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

    // --- Revogação do Open Finance ---

    [Fact]
    public async Task DeleteUserAccountAsync_WithBankConnectionsAndKey_ShouldRevokeEachConsentBeforeDeleting()
    {
        // Arrange
        ArrangeExistingUser(bankMcpApiKey: EncryptedApiKey);
        ArrangeBankConnections("item-1", "item-2");

        // Act
        var result = await _service.DeleteUserAccountAsync(UserId, Password);

        // Assert
        Assert.True(result);
        await _bankMcpClient.Received(1).DisconnectAsync(ApiKey, "item-1", Arg.Any<CancellationToken>());
        await _bankMcpClient.Received(1).DisconnectAsync(ApiKey, "item-2", Arg.Any<CancellationToken>());
        Received.InOrder(() =>
        {
            _bankMcpClient.DisconnectAsync(ApiKey, "item-1", Arg.Any<CancellationToken>());
            _bankMcpClient.DisconnectAsync(ApiKey, "item-2", Arg.Any<CancellationToken>());
            _bankConnectionRepo.DeleteManyByUserIdAsync(UserId);
            _recurringRepo.DeleteManyByUserIdAsync(UserId);
            _userRepo.DeleteAsync(UserId);
        });
        AssertLogsHaveNoPersonalData();
    }

    [Fact]
    public async Task DeleteUserAccountAsync_WhenFirstRevocationFails_ShouldTryOthersAndCompleteDeletion()
    {
        // Arrange
        ArrangeExistingUser(bankMcpApiKey: EncryptedApiKey);
        ArrangeBankConnections("item-1", "item-2");
        _bankMcpClient.DisconnectAsync(ApiKey, "item-1", Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new HttpRequestException($"falha com a chave {ApiKey}")));

        // Act
        var result = await _service.DeleteUserAccountAsync(UserId, Password);

        // Assert
        Assert.True(result);
        await _bankMcpClient.Received(1).DisconnectAsync(ApiKey, "item-2", Arg.Any<CancellationToken>());
        await _bankConnectionRepo.Received(1).DeleteManyByUserIdAsync(UserId);
        await _userRepo.Received(1).DeleteAsync(UserId);
        var warning = Assert.Single(WarningLogs());
        var message = warning.GetArguments()[2]!.ToString()!;
        Assert.Contains(UserId, message);
        Assert.Contains(nameof(HttpRequestException), message);
        AssertLogsHaveNoPersonalData();
    }

    [Fact]
    public async Task DeleteUserAccountAsync_WithBankConnectionsAndNoKey_ShouldSkipRevocationAndCompleteDeletion()
    {
        // Arrange
        ArrangeExistingUser(bankMcpApiKey: null);
        ArrangeBankConnections("item-1");

        // Act
        var result = await _service.DeleteUserAccountAsync(UserId, Password);

        // Assert
        Assert.True(result);
        await _bankMcpClient.DidNotReceiveWithAnyArgs().DisconnectAsync(default!, default!, default);
        await _bankConnectionRepo.Received(1).DeleteManyByUserIdAsync(UserId);
        await _userRepo.Received(1).DeleteAsync(UserId);
        Assert.Single(WarningLogs());
        AssertLogsHaveNoPersonalData();
    }

    [Fact]
    public async Task DeleteUserAccountAsync_WithUndecryptableKey_ShouldSkipRevocationAndCompleteDeletion()
    {
        // Arrange
        ArrangeExistingUser(bankMcpApiKey: EncryptedApiKey);
        ArrangeBankConnections("item-1");
        _encryptionService.Decrypt(EncryptedApiKey)
            .Returns(_ => throw new System.Security.Cryptography.CryptographicException("chave inválida"));

        // Act
        var result = await _service.DeleteUserAccountAsync(UserId, Password);

        // Assert
        Assert.True(result);
        await _bankMcpClient.DidNotReceiveWithAnyArgs().DisconnectAsync(default!, default!, default);
        await _bankConnectionRepo.Received(1).DeleteManyByUserIdAsync(UserId);
        await _userRepo.Received(1).DeleteAsync(UserId);
        var warning = Assert.Single(WarningLogs());
        Assert.Contains(nameof(System.Security.Cryptography.CryptographicException), warning.GetArguments()[2]!.ToString());
        AssertLogsHaveNoPersonalData();
    }

    [Fact]
    public async Task DeleteUserAccountAsync_WithoutBankConnections_ShouldNotCallBankMcp()
    {
        // Arrange
        ArrangeExistingUser(bankMcpApiKey: EncryptedApiKey);

        // Act
        var result = await _service.DeleteUserAccountAsync(UserId, Password);

        // Assert
        Assert.True(result);
        await _bankMcpClient.DidNotReceiveWithAnyArgs().DisconnectAsync(default!, default!, default);
        _encryptionService.DidNotReceiveWithAnyArgs().Decrypt(default!);
    }

    [Fact]
    public async Task DeleteUserAccountAsync_WithWrongPassword_ShouldNotRevokeConsents()
    {
        // Arrange
        ArrangeExistingUser("senha-correta", bankMcpApiKey: EncryptedApiKey);
        ArrangeBankConnections("item-1");

        // Act
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _service.DeleteUserAccountAsync(UserId, "senha-errada"));

        // Assert
        await _bankMcpClient.DidNotReceiveWithAnyArgs().DisconnectAsync(default!, default!, default);
        await _bankConnectionRepo.DidNotReceive().GetByUserIdAsync(Arg.Any<string>());
    }

    // --- UserDataCollections.CountPerCollectionAsync ---

    [Fact]
    public async Task CountPerCollectionAsync_ShouldReturnCountOfEachCollectionInDeletionOrder()
    {
        // Arrange — valor diferente por coleção (1, 2, ..., 26)
        for (var i = 0; i < _repositoriesInDeletionOrder.Count; i++)
        {
            ArrangeCount(_repositoriesInDeletionOrder[i].Repository, i + 1);
        }

        // Act
        var counts = await UserDataCollections.CountPerCollectionAsync(_unitOfWork, UserId);

        // Assert
        Assert.Equal(_repositoriesInDeletionOrder.Select(r => r.CollectionName), counts.Select(c => c.CollectionName));
        Assert.Equal(Enumerable.Range(1, 26).Select(i => (long)i), counts.Select(c => c.Count));
        foreach (var (_, repository) in _repositoriesInDeletionOrder)
        {
            Assert.DoesNotContain(repository.ReceivedCalls(), c =>
                c.GetMethodInfo().Name == nameof(IRepository<Account>.GetByUserIdAsync));
        }
    }

    // --- DeleteUserAccountAsAdminAsync ---

    [Fact]
    public async Task DeleteUserAccountAsAdminAsync_ShouldDeleteAllCollectionsAndUserAndReturnCounts()
    {
        // Arrange — usuário sem hash de senha: a variante administrativa não confere senha
        ArrangeExistingUserWithoutPassword();
        for (var i = 0; i < _repositoriesInDeletionOrder.Count; i++)
        {
            ArrangeCount(_repositoriesInDeletionOrder[i].Repository, i + 1);
        }

        // Act
        var result = await _service.DeleteUserAccountAsAdminAsync(UserId);

        // Assert
        Assert.Equal(_repositoriesInDeletionOrder.Select(r => r.CollectionName), result.DeletedCounts.Select(c => c.CollectionName));
        Assert.Equal(Enumerable.Range(1, 26).Select(i => (long)i), result.DeletedCounts.Select(c => c.Count));
        Assert.Equal(351, result.TotalDeleted);
        foreach (var (collectionName, repository) in _repositoriesInDeletionOrder)
        {
            Assert.True(DeleteCalls(repository) == 1, $"A coleção {collectionName} deveria ser apagada uma vez.");
        }
        await _userRepo.Received(1).DeleteAsync(UserId);
        await _unitOfWork.Received(1).SaveChangesAsync();
    }

    [Fact]
    public async Task DeleteUserAccountAsAdminAsync_WhenUserHasNoData_ShouldReturnZeroCountsForEveryCollection()
    {
        // Arrange
        ArrangeExistingUserWithoutPassword();

        // Act
        var result = await _service.DeleteUserAccountAsAdminAsync(UserId);

        // Assert
        Assert.Equal(UserDataCollections.All.Count, result.DeletedCounts.Count);
        Assert.All(result.DeletedCounts, c => Assert.Equal(0, c.Count));
        Assert.Equal(0, result.TotalDeleted);
        await _userRepo.Received(1).DeleteAsync(UserId);
    }

    [Fact]
    public async Task DeleteUserAccountAsAdminAsync_ShouldCountEachCollectionBeforeDeletingItAndDeleteUserLast()
    {
        // Arrange
        ArrangeExistingUserWithoutPassword();

        // Act
        await _service.DeleteUserAccountAsAdminAsync(UserId);

        // Assert — conta e apaga coleção por coleção, na ordem da lista; usuário por último
        Received.InOrder(() =>
        {
            _bankConnectionRepo.CountByUserIdAsync(UserId);
            _bankConnectionRepo.DeleteManyByUserIdAsync(UserId);
            _recurringRepo.CountByUserIdAsync(UserId);
            _recurringRepo.DeleteManyByUserIdAsync(UserId);
            _transactionRepo.CountByUserIdAsync(UserId);
            _transactionRepo.DeleteManyByUserIdAsync(UserId);
            _accountRepo.CountByUserIdAsync(UserId);
            _accountRepo.DeleteManyByUserIdAsync(UserId);
            _userPresenceRepo.CountByUserIdAsync(UserId);
            _userPresenceRepo.DeleteManyByUserIdAsync(UserId);
            _assistantConversationRepo.CountByUserIdAsync(UserId);
            _assistantConversationRepo.DeleteManyByUserIdAsync(UserId);
            _userRepo.DeleteAsync(UserId);
            _unitOfWork.SaveChangesAsync();
        });
    }

    [Fact]
    public async Task DeleteUserAccountAsAdminAsync_WhenUserNotFound_ShouldThrowKeyNotFoundExceptionAndDeleteNothing()
    {
        // Arrange
        _userRepo.GetByIdAsync(UserId).Returns((User?)null);

        // Act & Assert
        await Assert.ThrowsAsync<KeyNotFoundException>(() => _service.DeleteUserAccountAsAdminAsync(UserId));
        AssertNothingDeleted();
        await _bankConnectionRepo.DidNotReceive().GetByUserIdAsync(Arg.Any<string>());
        await _bankMcpClient.DidNotReceiveWithAnyArgs().DisconnectAsync(default!, default!, default);
    }

    [Fact]
    public async Task DeleteUserAccountAsAdminAsync_WhenCollectionDeletionFails_ShouldRethrowOriginalErrorAndKeepUser()
    {
        // Arrange — falha ao apagar transactions
        ArrangeExistingUserWithoutPassword();
        _transactionRepo.DeleteManyByUserIdAsync(UserId)
            .Returns(Task.FromException(new InvalidOperationException("falha simulada")));

        // Act
        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.DeleteUserAccountAsAdminAsync(UserId));

        // Assert — para na coleção que falhou; as seguintes e o usuário ficam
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
        await _unitOfWork.DidNotReceive().SaveChangesAsync();

        var error = Assert.Single(_logger.ReceivedCalls(), c =>
            c.GetMethodInfo().Name == nameof(ILogger.Log) && c.GetArguments()[0] is LogLevel.Error);
        var message = error.GetArguments()[2]!.ToString()!;
        Assert.Contains(UserId, message);
        Assert.DoesNotContain(UserEmail, message);
        Assert.DoesNotContain(UserName, message);
    }

    [Fact]
    public async Task DeleteUserAccountAsAdminAsync_RetryAfterFailure_ShouldCompleteDeletionWithRemainingCounts()
    {
        // Arrange — a primeira tentativa falha em transactions, depois de apagar as origens;
        // a nova tentativa encontra as origens vazias
        ArrangeExistingUserWithoutPassword();
        _recurringRepo.CountByUserIdAsync(UserId).Returns(3L, 0L);
        _transactionRepo.CountByUserIdAsync(UserId).Returns(7L, 7L);
        _transactionRepo.DeleteManyByUserIdAsync(UserId)
            .Returns(Task.FromException(new InvalidOperationException("falha simulada")), Task.CompletedTask);
        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.DeleteUserAccountAsAdminAsync(UserId));

        // Act
        var result = await _service.DeleteUserAccountAsAdminAsync(UserId);

        // Assert — a nova chamada conclui e conta o que ainda existia
        Assert.Equal(0, result.DeletedCounts.Single(c => c.CollectionName == "recurring_transactions").Count);
        Assert.Equal(7, result.DeletedCounts.Single(c => c.CollectionName == "transactions").Count);
        Assert.Equal(7, result.TotalDeleted);
        await _userRepo.Received(1).DeleteAsync(UserId);
        await _unitOfWork.Received(1).SaveChangesAsync();
    }

    [Fact]
    public async Task DeleteUserAccountAsAdminAsync_WithBankConnectionsAndKey_ShouldRevokeEachConsentBeforeDeleting()
    {
        // Arrange
        ArrangeExistingUserWithoutPassword(bankMcpApiKey: EncryptedApiKey);
        ArrangeBankConnections("item-1", "item-2");

        // Act
        await _service.DeleteUserAccountAsAdminAsync(UserId);

        // Assert
        Received.InOrder(() =>
        {
            _bankMcpClient.DisconnectAsync(ApiKey, "item-1", Arg.Any<CancellationToken>());
            _bankMcpClient.DisconnectAsync(ApiKey, "item-2", Arg.Any<CancellationToken>());
            _bankConnectionRepo.DeleteManyByUserIdAsync(UserId);
            _userRepo.DeleteAsync(UserId);
        });
        AssertLogsHaveNoPersonalData();
    }

    [Fact]
    public async Task DeleteUserAccountAsAdminAsync_WhenRevocationFails_ShouldStillCompleteDeletion()
    {
        // Arrange
        ArrangeExistingUserWithoutPassword(bankMcpApiKey: EncryptedApiKey);
        ArrangeBankConnections("item-1");
        _bankMcpClient.DisconnectAsync(ApiKey, "item-1", Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new HttpRequestException("serviço fora do ar")));

        // Act
        await _service.DeleteUserAccountAsAdminAsync(UserId);

        // Assert
        await _bankConnectionRepo.Received(1).DeleteManyByUserIdAsync(UserId);
        await _userRepo.Received(1).DeleteAsync(UserId);
        Assert.Single(WarningLogs());
        AssertLogsHaveNoPersonalData();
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

    private void ArrangeExistingUser(string password = Password, string? bankMcpApiKey = null)
    {
        var user = new User
        {
            Id = UserId,
            Name = UserName,
            Email = UserEmail,
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(password),
            BankMcpApiKey = bankMcpApiKey,
        };
        _userRepo.GetByIdAsync(UserId).Returns(user);
    }

    private void ArrangeExistingUserWithoutPassword(string? bankMcpApiKey = null)
    {
        // Hash vazio: BCrypt.Verify lançaria exceção se a senha fosse conferida
        var user = new User
        {
            Id = UserId,
            Name = UserName,
            Email = UserEmail,
            PasswordHash = string.Empty,
            BankMcpApiKey = bankMcpApiKey,
        };
        _userRepo.GetByIdAsync(UserId).Returns(user);
    }

    private void ArrangeBankConnections(params string[] externalConnectionIds)
    {
        var connections = externalConnectionIds
            .Select(id => new BankConnection { UserId = UserId, ExternalConnectionId = id })
            .ToArray();
        _bankConnectionRepo.GetByUserIdAsync(UserId).Returns(connections);
    }

    private void AssertLogsHaveNoPersonalData()
    {
        foreach (var call in _logger.ReceivedCalls().Where(c => c.GetMethodInfo().Name == nameof(ILogger.Log)))
        {
            var message = call.GetArguments()[2]!.ToString()!;
            Assert.DoesNotContain(ApiKey, message);
            Assert.DoesNotContain(EncryptedApiKey, message);
            Assert.DoesNotContain(UserEmail, message);
            Assert.DoesNotContain(UserName, message);
            Assert.Null(call.GetArguments()[3]);
        }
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
