using MoneyManager.Application.Services;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Interfaces;
using NSubstitute;
using Xunit;

namespace MoneyManager.Tests.Application.Services;

public class AccountStatementImportEligibilityServiceTests
{
    private const string UserId = "user-1";

    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly IRepository<Account> _accounts = Substitute.For<IRepository<Account>>();
    private readonly IBankConnectionRepository _connections = Substitute.For<IBankConnectionRepository>();
    private readonly AccountStatementImportEligibilityService _service;

    public AccountStatementImportEligibilityServiceTests()
    {
        _unitOfWork.Accounts.Returns(_accounts);
        _unitOfWork.BankConnections.Returns(_connections);
        _accounts.GetByUserIdAsync(UserId).Returns([]);
        _connections.GetByUserIdAsync(UserId).Returns([]);
        _service = new AccountStatementImportEligibilityService(_unitOfWork);
    }

    private static Account Account(string id, AccountType type, string name = "Conta", bool deleted = false, string userId = UserId) =>
        new() { Id = id, UserId = userId, Name = name, Type = type, IsDeleted = deleted };

    private static BankConnection Connection(BankConnectionStatus status, string entityType, string? accountId, bool deleted = false) => new()
    {
        UserId = UserId,
        Status = status,
        IsDeleted = deleted,
        SelectedAccounts = [new SelectedBankAccount { MoneyManagerEntityType = entityType, MoneyManagerAccountId = accountId }]
    };

    [Theory]
    [InlineData(BankConnectionStatus.Connected, true)]
    [InlineData(BankConnectionStatus.Error, true)]
    [InlineData(BankConnectionStatus.Disconnected, false)]
    public async Task IsSyncedByOpenFinanceAsync_ShouldDependOnConnectionStatus(BankConnectionStatus status, bool expected)
    {
        // Arrange
        _connections.GetByUserIdAsync(UserId).Returns([Connection(status, "Account", "acc-1")]);

        // Act
        var synced = await _service.IsSyncedByOpenFinanceAsync(UserId, "acc-1");

        // Assert
        Assert.Equal(expected, synced);
    }

    [Fact]
    public async Task IsSyncedByOpenFinanceAsync_WithDeletedConnection_ShouldReturnFalse()
    {
        // Arrange
        _connections.GetByUserIdAsync(UserId).Returns([Connection(BankConnectionStatus.Connected, "Account", "acc-1", deleted: true)]);

        // Act & Assert
        Assert.False(await _service.IsSyncedByOpenFinanceAsync(UserId, "acc-1"));
    }

    [Fact]
    public async Task IsSyncedByOpenFinanceAsync_WhenLinkIsCreditCardWithSameId_ShouldReturnFalse()
    {
        // Arrange
        _connections.GetByUserIdAsync(UserId).Returns([Connection(BankConnectionStatus.Connected, "CreditCard", "acc-1")]);

        // Act & Assert
        Assert.False(await _service.IsSyncedByOpenFinanceAsync(UserId, "acc-1"));
    }

    [Fact]
    public async Task IsSyncedByOpenFinanceAsync_WhenAnotherAccountIsLinked_ShouldReturnFalse()
    {
        // Arrange
        _connections.GetByUserIdAsync(UserId).Returns([Connection(BankConnectionStatus.Connected, "Account", "acc-2")]);

        // Act & Assert
        Assert.False(await _service.IsSyncedByOpenFinanceAsync(UserId, "acc-1"));
    }

    [Fact]
    public async Task GetAccountsAsync_ShouldListOnlySupportedActiveAccountsOfTheUserByName()
    {
        // Arrange
        _accounts.GetByUserIdAsync(UserId).Returns([
            Account("checking", AccountType.Checking, "Nubank"),
            Account("savings", AccountType.Savings, "Caixa poupança"),
            Account("investment", AccountType.Investment, "Corretora"),
            Account("cash", AccountType.Cash, "Carteira"),
            Account("deleted", AccountType.Checking, "Antiga", deleted: true),
            Account("other-user", AccountType.Checking, "De outro", userId: "user-2")
        ]);

        // Act
        var accounts = await _service.GetAccountsAsync(UserId);

        // Assert
        Assert.Equal(["savings", "investment", "checking"], accounts.Select(a => a.Account.Id));
        Assert.All(accounts, a => Assert.False(a.IsSyncedByOpenFinance));
    }

    [Fact]
    public async Task GetAccountsAsync_ShouldFlagAccountsSyncedByActiveConnections()
    {
        // Arrange
        _accounts.GetByUserIdAsync(UserId).Returns([
            Account("connected", AccountType.Checking, "A"),
            Account("error", AccountType.Savings, "B"),
            Account("disconnected", AccountType.Checking, "C"),
            Account("deleted-connection", AccountType.Checking, "D"),
            Account("free", AccountType.Investment, "E")
        ]);
        _connections.GetByUserIdAsync(UserId).Returns([
            Connection(BankConnectionStatus.Connected, "Account", "connected"),
            Connection(BankConnectionStatus.Error, "Account", "error"),
            Connection(BankConnectionStatus.Disconnected, "Account", "disconnected"),
            Connection(BankConnectionStatus.Connected, "Account", "deleted-connection", deleted: true)
        ]);

        // Act
        var accounts = (await _service.GetAccountsAsync(UserId)).ToDictionary(a => a.Account.Id, a => a.IsSyncedByOpenFinance);

        // Assert
        Assert.True(accounts["connected"]);
        Assert.True(accounts["error"]);
        Assert.False(accounts["disconnected"]);
        Assert.False(accounts["deleted-connection"]);
        Assert.False(accounts["free"]);
    }

    [Theory]
    [InlineData(AccountType.Checking, true)]
    [InlineData(AccountType.Savings, true)]
    [InlineData(AccountType.Investment, true)]
    [InlineData(AccountType.Cash, false)]
    public void IsSupportedType_ShouldAcceptOnlyBankAccounts(AccountType type, bool expected)
    {
        // Act & Assert
        Assert.Equal(expected, AccountStatementImportEligibilityService.IsSupportedType(type));
    }
}
