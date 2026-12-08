using System.Text.Json;
using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.Services;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Exceptions;
using MoneyManager.Domain.Interfaces;
using NSubstitute;
using Xunit;

namespace MoneyManager.Tests.Application.Services;

public class InactiveAccountDeletionAdminServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 15, 0, 0, TimeSpan.Zero);
    private static readonly DateTime NowUtc = Now.UtcDateTime;
    private static readonly DateTime CycleAccessAt = NowUtc.AddDays(-80);
    private static readonly DateTime DeletionEligibleAt = NowUtc.AddDays(-5);

    private const string UserId = "507f1f77bcf86cd799439011";
    private const string UserEmail = "pessoa@exemplo.com";
    private const string UserName = "Pessoa Exemplo";

    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly IUserRepository _users = Substitute.For<IUserRepository>();
    private readonly IUserPresenceRepository _presences = Substitute.For<IUserPresenceRepository>();
    private readonly IUserInactivityNoticeRepository _notices = Substitute.For<IUserInactivityNoticeRepository>();
    private readonly ISubscriptionRepository _subscriptions = Substitute.For<ISubscriptionRepository>();
    private readonly IBankConnectionRepository _bankConnections = Substitute.For<IBankConnectionRepository>();
    private readonly ITransactionRepository _transactions = Substitute.For<ITransactionRepository>();
    private readonly IInactiveAccountDeletionRequestRepository _requests = Substitute.For<IInactiveAccountDeletionRequestRepository>();
    private readonly InactiveAccountDeletionAdminService _service;

    public InactiveAccountDeletionAdminServiceTests()
    {
        _unitOfWork.Users.Returns(_users);
        _unitOfWork.UserPresences.Returns(_presences);
        _unitOfWork.UserInactivityNotices.Returns(_notices);
        _unitOfWork.Subscriptions.Returns(_subscriptions);
        _unitOfWork.BankConnections.Returns(_bankConnections);
        _unitOfWork.Transactions.Returns(_transactions);
        _unitOfWork.InactiveAccountDeletionRequests.Returns(_requests);
        _requests.TryCreateAsync(Arg.Any<InactiveAccountDeletionRequest>()).Returns(true);

        _presences.GetByUserIdAsync(UserId).Returns(Array.Empty<UserPresence>());
        _notices.GetByUserIdAsync(UserId).Returns(Array.Empty<UserInactivityNotice>());
        _bankConnections.GetByUserIdAsync(UserId).Returns(Array.Empty<BankConnection>());
        _subscriptions.GetByUserIdAsync(UserId).Returns((Subscription?)null);

        _service = new InactiveAccountDeletionAdminService(_unitOfWork, new FixedTimeProvider(Now));
    }

    [Fact]
    public async Task GetDeletionInfoAsync_WithEligibleUser_ShouldReturnEligibilityCountsAndBankConnections()
    {
        // Arrange
        ArrangeUser();
        ArrangePresence(CycleAccessAt);
        ArrangeFinalNotice(DeletionEligibleAt);
        _transactions.CountByUserIdAsync(UserId).Returns(10L);
        // Duas conexões na coleção, uma delas desconectada (o repositório devolve só a ativa)
        _bankConnections.CountByUserIdAsync(UserId).Returns(2L);
        _bankConnections.GetByUserIdAsync(UserId).Returns(new[]
        {
            new BankConnection { UserId = UserId },
        });

        // Act
        var info = await _service.GetDeletionInfoAsync(UserId);

        // Assert
        Assert.NotNull(info);
        Assert.Equal(UserId, info.UserId);
        Assert.Equal("Eligible", info.Eligibility);
        Assert.Equal(DeletionEligibleAt, info.DeletionEligibleAt);
        Assert.Equal(UserDataCollections.All.Select(c => c.CollectionName), info.Collections.Select(c => c.CollectionName));
        Assert.Equal(10, info.Collections.Single(c => c.CollectionName == "transactions").Count);
        Assert.Equal(2, info.Collections.Single(c => c.CollectionName == "bank_connections").Count);
        Assert.Equal(12, info.TotalDocuments);
        Assert.Equal(1, info.ActiveBankConnectionCount);
        Assert.True(info.HasActiveBankConnection);
    }

    [Fact]
    public async Task GetDeletionInfoAsync_ShouldCountInDatabaseWithoutLoadingDocuments()
    {
        // Arrange
        ArrangeUser();

        // Act
        await _service.GetDeletionInfoAsync(UserId);

        // Assert
        await _transactions.Received(1).CountByUserIdAsync(UserId);
        await _transactions.DidNotReceive().GetByUserIdAsync(Arg.Any<string>());
    }

    [Fact]
    public async Task GetDeletionInfoAsync_WithDisconnectedBankConnection_ShouldNotCountAsActive()
    {
        // Arrange
        ArrangeUser();
        _bankConnections.GetByUserIdAsync(UserId).Returns(new[]
        {
            new BankConnection { UserId = UserId, IsDeleted = true },
        });

        // Act
        var info = await _service.GetDeletionInfoAsync(UserId);

        // Assert
        Assert.NotNull(info);
        Assert.Equal(0, info.ActiveBankConnectionCount);
        Assert.False(info.HasActiveBankConnection);
    }

    [Fact]
    public async Task GetDeletionInfoAsync_WithGracePeriodNotOver_ShouldReturnCodeAndDate()
    {
        // Arrange
        ArrangeUser();
        ArrangePresence(CycleAccessAt);
        ArrangeFinalNotice(NowUtc.AddDays(4));

        // Act
        var info = await _service.GetDeletionInfoAsync(UserId);

        // Assert
        Assert.NotNull(info);
        Assert.Equal("GracePeriodNotOver", info.Eligibility);
        Assert.Equal(NowUtc.AddDays(4), info.DeletionEligibleAt);
    }

    [Fact]
    public async Task GetDeletionInfoAsync_WithPremiumInForce_ShouldReturnPremiumActive()
    {
        // Arrange
        ArrangeUser();
        ArrangePresence(CycleAccessAt);
        ArrangeFinalNotice(DeletionEligibleAt);
        _subscriptions.GetByUserIdAsync(UserId).Returns(new Subscription
        {
            UserId = UserId,
            Plan = PlanType.Premium,
            Status = SubscriptionStatus.PastDue,
        });

        // Act
        var info = await _service.GetDeletionInfoAsync(UserId);

        // Assert
        Assert.NotNull(info);
        Assert.Equal("PremiumActive", info.Eligibility);
    }

    [Fact]
    public async Task GetDeletionInfoAsync_WhenUserReturnedAfterNotice_ShouldReturnReturnedAfterNotice()
    {
        // Arrange — último acesso depois da referência do ciclo do aviso
        ArrangeUser();
        ArrangePresence(NowUtc.AddDays(-1));
        ArrangeFinalNotice(DeletionEligibleAt);

        // Act
        var info = await _service.GetDeletionInfoAsync(UserId);

        // Assert
        Assert.NotNull(info);
        Assert.Equal("ReturnedAfterNotice", info.Eligibility);
    }

    [Fact]
    public async Task GetDeletionInfoAsync_WithoutPresenceButWithNotice_ShouldUseCycleReference()
    {
        // Arrange — sem presença: a referência é a do ciclo gravado, sem consultar o marco
        ArrangeUser();
        ArrangeFinalNotice(DeletionEligibleAt);

        // Act
        var info = await _service.GetDeletionInfoAsync(UserId);

        // Assert
        Assert.NotNull(info);
        Assert.Equal("Eligible", info.Eligibility);
        await _presences.DidNotReceive().GetOldestPresenceCreatedAtAsync();
    }

    [Fact]
    public async Task GetDeletionInfoAsync_WithoutPresenceAndNotice_ShouldUseFallbackAndReturnFinalNoticeNotSent()
    {
        // Arrange
        ArrangeUser();
        _presences.GetOldestPresenceCreatedAtAsync().Returns(NowUtc.AddDays(-200));

        // Act
        var info = await _service.GetDeletionInfoAsync(UserId);

        // Assert
        Assert.NotNull(info);
        Assert.Equal("FinalNoticeNotSent", info.Eligibility);
        Assert.Null(info.DeletionEligibleAt);
        await _presences.Received(1).GetOldestPresenceCreatedAtAsync();
    }

    [Fact]
    public async Task GetDeletionInfoAsync_WhenUserNotFound_ShouldReturnNullWithoutCounting()
    {
        // Arrange
        _users.GetByIdAsync(UserId).Returns((User?)null);

        // Act
        var info = await _service.GetDeletionInfoAsync(UserId);

        // Assert
        Assert.Null(info);
        await _transactions.DidNotReceive().CountByUserIdAsync(Arg.Any<string>());
    }

    [Fact]
    public async Task GetDeletionInfoAsync_WhenUserIsDeleted_ShouldReturnNull()
    {
        // Arrange
        ArrangeUser(isDeleted: true);

        // Act
        var info = await _service.GetDeletionInfoAsync(UserId);

        // Assert
        Assert.Null(info);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("nao-e-um-objectid")]
    public async Task GetDeletionInfoAsync_WithInvalidId_ShouldReturnNullWithoutQuerying(string userId)
    {
        // Act
        var info = await _service.GetDeletionInfoAsync(userId);

        // Assert
        Assert.Null(info);
        await _users.DidNotReceive().GetByIdAsync(Arg.Any<string>());
    }

    [Fact]
    public async Task GetDeletionInfoAsync_ResponseShouldNotContainPersonalData()
    {
        // Arrange
        ArrangeUser();
        ArrangePresence(CycleAccessAt);
        ArrangeFinalNotice(DeletionEligibleAt);

        // Act
        var info = await _service.GetDeletionInfoAsync(UserId);

        // Assert
        var json = JsonSerializer.Serialize(info);
        Assert.DoesNotContain(UserEmail, json);
        Assert.DoesNotContain(UserName, json);
    }

    // --- Pedido de exclusão ---

    [Fact]
    public async Task RequestDeletionAsync_WithEligibleAccountAndMatchingEmail_ShouldCreatePendingRequestWithoutTheEmail()
    {
        // Arrange — e-mail digitado com maiúsculas e espaços nas pontas
        ArrangeEligible();
        InactiveAccountDeletionRequest? created = null;
        _requests.TryCreateAsync(Arg.Do<InactiveAccountDeletionRequest>(r => created = r)).Returns(true);

        // Act
        var result = await _service.RequestDeletionAsync(UserId, Request("  PESSOA@Exemplo.com "), "admin.ana");

        // Assert
        Assert.NotNull(created);
        Assert.Equal(UserId, created!.UserId);
        Assert.Equal("admin.ana", created.RequestedBy);
        Assert.Equal("Conta sem uso há mais de 75 dias", created.Reason);
        Assert.Equal(NowUtc, created.RequestedAt);
        Assert.DoesNotContain(UserEmail, JsonSerializer.Serialize(created), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(created.Id, result.RequestId);
        Assert.Equal(UserId, result.UserId);
        Assert.Equal("Pending", result.Status);
        Assert.Equal(NowUtc, result.RequestedAt);
        Assert.False(result.AlreadyQueued);
    }

    [Fact]
    public async Task RequestDeletionAsync_WithActiveRequestAlready_ShouldReturnItAsAlreadyQueued()
    {
        // Arrange
        ArrangeEligible();
        _requests.TryCreateAsync(Arg.Any<InactiveAccountDeletionRequest>()).Returns(false);
        var active = new InactiveAccountDeletionRequest
        {
            UserId = UserId,
            Status = InactiveAccountDeletionRequestStatus.Processing,
            RequestedAt = NowUtc.AddMinutes(-1),
        };
        _requests.GetActiveByUserIdAsync(UserId).Returns(active);

        // Act
        var result = await _service.RequestDeletionAsync(UserId, Request(UserEmail), "admin");

        // Assert
        Assert.True(result.AlreadyQueued);
        Assert.Equal(active.Id, result.RequestId);
        Assert.Equal("Processing", result.Status);
        await _requests.Received(1).TryCreateAsync(Arg.Any<InactiveAccountDeletionRequest>());
    }

    [Fact]
    public async Task RequestDeletionAsync_WhenTheActiveRequestFinishesInBetween_ShouldTryToCreateAgain()
    {
        // Arrange — o pedido ativo terminou entre a recusa do índice e a leitura
        ArrangeEligible();
        _requests.TryCreateAsync(Arg.Any<InactiveAccountDeletionRequest>()).Returns(false, true);
        _requests.GetActiveByUserIdAsync(UserId).Returns((InactiveAccountDeletionRequest?)null);

        // Act
        var result = await _service.RequestDeletionAsync(UserId, Request(UserEmail), "admin");

        // Assert
        Assert.False(result.AlreadyQueued);
        await _requests.Received(2).TryCreateAsync(Arg.Any<InactiveAccountDeletionRequest>());
    }

    [Fact]
    public async Task RequestDeletionAsync_WhenItCannotCreateNorFindTheActiveRequest_ShouldThrow()
    {
        // Arrange
        ArrangeEligible();
        _requests.TryCreateAsync(Arg.Any<InactiveAccountDeletionRequest>()).Returns(false);
        _requests.GetActiveByUserIdAsync(UserId).Returns((InactiveAccountDeletionRequest?)null);

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => _service.RequestDeletionAsync(UserId, Request(UserEmail), "admin"));
    }

    [Fact]
    public async Task RequestDeletionAsync_WithDifferentEmail_ShouldRejectWithoutCreatingOrEchoingTheEmails()
    {
        // Arrange
        ArrangeEligible();

        // Act
        var ex = await Assert.ThrowsAsync<InactiveAccountDeletionRejectedException>(
            () => _service.RequestDeletionAsync(UserId, Request("outra.pessoa@exemplo.com"), "admin"));

        // Assert
        Assert.Equal(InactiveAccountDeletionRejectedException.EmailMismatchCode, ex.Code);
        Assert.DoesNotContain(UserEmail, ex.Message);
        Assert.DoesNotContain("outra.pessoa", ex.Message);
        await _requests.DidNotReceive().TryCreateAsync(Arg.Any<InactiveAccountDeletionRequest>());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RequestDeletionAsync_WithMissingOrDeletedUser_ShouldThrowKeyNotFound(bool userIsDeleted)
    {
        // Arrange
        if (userIsDeleted)
            ArrangeUser(isDeleted: true);
        else
            _users.GetByIdAsync(UserId).Returns((User?)null);

        // Act & Assert
        await Assert.ThrowsAsync<KeyNotFoundException>(
            () => _service.RequestDeletionAsync(UserId, Request(UserEmail), "admin"));
        await _requests.DidNotReceive().TryCreateAsync(Arg.Any<InactiveAccountDeletionRequest>());
    }

    [Fact]
    public async Task RequestDeletionAsync_WithInvalidId_ShouldThrowKeyNotFound()
    {
        // Act & Assert
        await Assert.ThrowsAsync<KeyNotFoundException>(
            () => _service.RequestDeletionAsync("id-invalido", Request(UserEmail), "admin"));
    }

    [Fact]
    public async Task RequestDeletionAsync_WithPremiumInForce_ShouldRejectWithTheRuleCode()
    {
        // Arrange
        ArrangeEligible();
        _subscriptions.GetByUserIdAsync(UserId).Returns(new Subscription
        {
            UserId = UserId, Plan = PlanType.Premium, Status = SubscriptionStatus.Active,
        });

        // Act
        var ex = await Assert.ThrowsAsync<InactiveAccountDeletionRejectedException>(
            () => _service.RequestDeletionAsync(UserId, Request(UserEmail), "admin"));

        // Assert
        Assert.Equal("PremiumActive", ex.Code);
        Assert.Equal("A conta tem plano premium em vigor.", ex.Message);
        await _requests.DidNotReceive().TryCreateAsync(Arg.Any<InactiveAccountDeletionRequest>());
    }

    [Fact]
    public async Task RequestDeletionAsync_WhenUserReturnedAfterTheNotice_ShouldRejectAsReturnedAfterNotice()
    {
        // Arrange — acesso depois da referência do ciclo do aviso
        ArrangeUser();
        ArrangePresence(CycleAccessAt.AddDays(70));
        ArrangeFinalNotice(DeletionEligibleAt);

        // Act
        var ex = await Assert.ThrowsAsync<InactiveAccountDeletionRejectedException>(
            () => _service.RequestDeletionAsync(UserId, Request(UserEmail), "admin"));

        // Assert
        Assert.Equal("ReturnedAfterNotice", ex.Code);
    }

    [Fact]
    public async Task RequestDeletionAsync_WithoutFinalNotice_ShouldRejectAsFinalNoticeNotSent()
    {
        // Arrange
        ArrangeUser();
        ArrangePresence(CycleAccessAt);

        // Act
        var ex = await Assert.ThrowsAsync<InactiveAccountDeletionRejectedException>(
            () => _service.RequestDeletionAsync(UserId, Request(UserEmail), "admin"));

        // Assert
        Assert.Equal("FinalNoticeNotSent", ex.Code);
    }

    [Fact]
    public async Task RequestDeletionAsync_BeforeTheGracePeriodEnds_ShouldRejectWithTheDateInBrasilia()
    {
        // Arrange — 9 de dezembro, 01:00 UTC = 8 de dezembro, 22:00 em Brasília
        var eligibleAt = new DateTime(2026, 12, 9, 1, 0, 0, DateTimeKind.Utc);
        ArrangeUser();
        ArrangePresence(CycleAccessAt);
        ArrangeFinalNotice(eligibleAt);

        // Act
        var ex = await Assert.ThrowsAsync<InactiveAccountDeletionRejectedException>(
            () => _service.RequestDeletionAsync(UserId, Request(UserEmail), "admin"));

        // Assert
        Assert.Equal("GracePeriodNotOver", ex.Code);
        Assert.Equal(eligibleAt, ex.DeletionEligibleAt);
        Assert.Equal("O prazo para a exclusão termina em 08/12/2026.", ex.Message);
    }

    private void ArrangeEligible()
    {
        ArrangeUser();
        ArrangePresence(CycleAccessAt);
        ArrangeFinalNotice(DeletionEligibleAt);
    }

    private static InactiveAccountDeletionRequestDto Request(string confirmEmail) => new()
    {
        ConfirmEmail = confirmEmail,
        Reason = "  Conta sem uso há mais de 75 dias  ",
    };

    private void ArrangeUser(bool isDeleted = false)
        => _users.GetByIdAsync(UserId).Returns(new User
        {
            Id = UserId,
            Name = UserName,
            Email = UserEmail,
            IsDeleted = isDeleted,
        });

    private void ArrangePresence(DateTime lastAccessAt)
        => _presences.GetByUserIdAsync(UserId).Returns(new[]
        {
            new UserPresence { UserId = UserId, LastAccessAt = lastAccessAt },
        });

    private void ArrangeFinalNotice(DateTime deletionEligibleAt)
        => _notices.GetByUserIdAsync(UserId).Returns(new[]
        {
            new UserInactivityNotice
            {
                UserId = UserId,
                CycleAccessAt = CycleAccessAt,
                FinalNoticeSentAt = deletionEligibleAt.AddDays(-15),
                DeletionEligibleAt = deletionEligibleAt,
            },
        });
}
