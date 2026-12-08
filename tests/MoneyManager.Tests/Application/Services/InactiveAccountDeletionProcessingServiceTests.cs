using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using MoneyManager.Application.Services;
using MoneyManager.Application.Services.Email;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Interfaces;
using MoneyManager.Observability;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace MoneyManager.Tests.Application.Services;

public class InactiveAccountDeletionProcessingServiceTests
{
    private const string UserId = "507f1f77bcf86cd799439011";
    private const string RequestId = "6650a1b2c3d4e5f6a7b8c9d0";
    private const string OtherRequestId = "6650a1b2c3d4e5f6a7b8c9d1";
    private const string UserEmail = "pessoa.sigilosa@exemplo.com";
    private const string UserName = "Pessoa Sigilosa";
    private const string WebBaseUrl = "https://moneymanager.com.br/";

    private static readonly DateTime Now = new(2026, 12, 8, 15, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime CycleAccessAt = Now.AddDays(-80);
    private static readonly DateTime FinalNoticeSentAt = Now.AddDays(-20);
    private static readonly DateTime DeletionEligibleAt = Now.AddDays(-5);
    private static readonly InactiveAccountDeletionProcessingSettings Settings = new();

    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly IInactiveAccountDeletionRequestRepository _requests = Substitute.For<IInactiveAccountDeletionRequestRepository>();
    private readonly IUserRepository _users = Substitute.For<IUserRepository>();
    private readonly IUserPresenceRepository _presences = Substitute.For<IUserPresenceRepository>();
    private readonly IUserInactivityNoticeRepository _notices = Substitute.For<IUserInactivityNoticeRepository>();
    private readonly ISubscriptionRepository _subscriptions = Substitute.For<ISubscriptionRepository>();
    private readonly IAccountDeletionService _accountDeletion = Substitute.For<IAccountDeletionService>();
    private readonly IEmailOutboxService _emailOutbox = Substitute.For<IEmailOutboxService>();
    private readonly IProcessLogger _processLogger = Substitute.For<IProcessLogger>();
    private readonly ListLogger<InactiveAccountDeletionProcessingService> _logger = new();
    private readonly List<Dictionary<string, object?>> _processData = [];
    private readonly InactiveAccountDeletionProcessingService _service;

    public InactiveAccountDeletionProcessingServiceTests()
    {
        _unitOfWork.InactiveAccountDeletionRequests.Returns(_requests);
        _unitOfWork.Users.Returns(_users);
        _unitOfWork.UserPresences.Returns(_presences);
        _unitOfWork.UserInactivityNotices.Returns(_notices);
        _unitOfWork.Subscriptions.Returns(_subscriptions);

        _requests.ReleaseStuckAsync(Arg.Any<DateTime>(), Arg.Any<int>(), Arg.Any<string>(), Arg.Any<DateTime>())
            .Returns(new InactiveAccountDeletionStuckRelease(0, 0));
        _requests.ClaimNextAsync(Arg.Any<DateTime>()).Returns((InactiveAccountDeletionRequest?)null);
        _requests.GetByUserIdAsync(UserId).Returns(Array.Empty<InactiveAccountDeletionRequest>());

        // Conta elegível por padrão: presença no ciclo do aviso final e prazo vencido
        _users.GetByIdAsync(UserId).Returns(new User { Id = UserId, Name = UserName, Email = UserEmail });
        ArrangePresence(CycleAccessAt);
        ArrangeFinalNotice();
        _subscriptions.GetByUserIdAsync(UserId).Returns((Subscription?)null);

        _accountDeletion.DeleteUserAccountAsAdminAsync(UserId).Returns(new AccountDeletionResult(
        [
            new UserDataCollectionCount("transactions", 10),
            new UserDataCollectionCount("accounts", 2),
        ]));

        _processLogger.AddStep(Arg.Any<string>(), Arg.Do<Dictionary<string, object?>?>(d => { if (d is not null) _processData.Add(d); }));
        _processLogger.AddWarning(Arg.Any<string>(), Arg.Do<Dictionary<string, object?>?>(d => { if (d is not null) _processData.Add(d); }));

        _service = new InactiveAccountDeletionProcessingService(
            _unitOfWork,
            _accountDeletion,
            _emailOutbox,
            new EmailOptions { WebBaseUrl = WebBaseUrl },
            _processLogger,
            _logger);
    }

    [Fact]
    public async Task ProcessPendingAsync_WithEligibleAccount_ShouldQueueEmailWithoutUserBeforeDeletingAndCompleteWithCounts()
    {
        // Arrange
        Claim(Request());

        // Act
        var summary = await _service.ProcessPendingAsync(Now, Settings, CancellationToken.None);

        // Assert
        Assert.Equal(1, summary.Completed);
        Received.InOrder(() =>
        {
            _emailOutbox.EnqueueAsync(
                EmailType.InactiveAccountDeleted,
                null,
                UserEmail,
                Arg.Is<IReadOnlyDictionary<string, string>>(p =>
                    p[EmailTemplateCatalog.Name] == UserName
                    && p[EmailTemplateCatalog.Link] == "https://moneymanager.com.br/register"));
            _requests.MarkDeletedEmailQueuedAsync(RequestId, Now);
            _accountDeletion.DeleteUserAccountAsAdminAsync(UserId);
            _requests.CompleteAsync(
                RequestId,
                Arg.Is<IReadOnlyDictionary<string, long>>(c => c["transactions"] == 10 && c["accounts"] == 2 && c.Count == 2),
                12,
                Now);
        });
        await _requests.DidNotReceive().CancelAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<DateTime>());
        await _requests.DidNotReceive().FailAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<DateTime>());
    }

    [Fact]
    public async Task ProcessPendingAsync_WhenUserReturnedAfterTheNotice_ShouldCancelWithoutSendingOrDeleting()
    {
        // Arrange — acesso depois da referência do ciclo do aviso final
        ArrangePresence(CycleAccessAt.AddDays(70));
        Claim(Request());

        // Act
        var summary = await _service.ProcessPendingAsync(Now, Settings, CancellationToken.None);

        // Assert
        Assert.Equal(1, summary.Cancelled);
        await _requests.Received(1).CancelAsync(RequestId, "ReturnedAfterNotice", Now);
        await AssertNothingSentOrDeletedAsync();
    }

    [Theory]
    [InlineData(SubscriptionStatus.Trial)]
    [InlineData(SubscriptionStatus.Active)]
    [InlineData(SubscriptionStatus.PastDue)]
    public async Task ProcessPendingAsync_WhenUserHasPremiumInForce_ShouldCancelWithoutSendingOrDeleting(SubscriptionStatus status)
    {
        // Arrange
        _subscriptions.GetByUserIdAsync(UserId).Returns(new Subscription { UserId = UserId, Plan = PlanType.Premium, Status = status });
        Claim(Request());

        // Act
        await _service.ProcessPendingAsync(Now, Settings, CancellationToken.None);

        // Assert
        await _requests.Received(1).CancelAsync(RequestId, "PremiumActive", Now);
        await AssertNothingSentOrDeletedAsync();
    }

    [Fact]
    public async Task ProcessPendingAsync_WhenUserWasAlreadyDeleted_ShouldCancelAsUserNotFound()
    {
        // Arrange
        _users.GetByIdAsync(UserId).Returns((User?)null);
        Claim(Request());

        // Act
        var summary = await _service.ProcessPendingAsync(Now, Settings, CancellationToken.None);

        // Assert
        Assert.Equal(1, summary.Cancelled);
        await _requests.Received(1).CancelAsync(RequestId, "UserNotFound", Now);
        await AssertNothingSentOrDeletedAsync();
    }

    [Fact]
    public async Task ProcessPendingAsync_WithUserIdOutOfFormat_ShouldCancelAsUserNotFoundWithoutQueryingTheUser()
    {
        // Arrange
        Claim(Request(userId: "id-invalido"));

        // Act
        await _service.ProcessPendingAsync(Now, Settings, CancellationToken.None);

        // Assert
        await _requests.Received(1).CancelAsync(RequestId, "UserNotFound", Now);
        await _users.DidNotReceive().GetByIdAsync(Arg.Any<string>());
    }

    [Fact]
    public async Task ProcessPendingAsync_WhenGracePeriodIsNotOver_ShouldCancelWithTheRuleCode()
    {
        // Arrange
        ArrangeFinalNotice(deletionEligibleAt: Now.AddSeconds(1));
        Claim(Request());

        // Act
        await _service.ProcessPendingAsync(Now, Settings, CancellationToken.None);

        // Assert
        await _requests.Received(1).CancelAsync(RequestId, "GracePeriodNotOver", Now);
        await AssertNothingSentOrDeletedAsync();
    }

    [Fact]
    public async Task ProcessPendingAsync_WhenDeletionFailsMidway_ShouldFailWithOnlyTheErrorTypeAndKeepTheEmailMark()
    {
        // Arrange
        _accountDeletion.DeleteUserAccountAsAdminAsync(UserId)
            .ThrowsAsync(new InvalidOperationException($"falha com {UserEmail}"));
        Claim(Request());

        // Act
        var summary = await _service.ProcessPendingAsync(Now, Settings, CancellationToken.None);

        // Assert
        Assert.Equal(1, summary.Failed);
        await _requests.Received(1).MarkDeletedEmailQueuedAsync(RequestId, Now);
        await _requests.Received(1).FailAsync(RequestId, nameof(InvalidOperationException), Now);
        await _requests.DidNotReceive().CompleteAsync(
            Arg.Any<string>(), Arg.Any<IReadOnlyDictionary<string, long>>(), Arg.Any<long>(), Arg.Any<DateTime>());
        AssertNoPersonalData();
    }

    [Fact]
    public async Task ProcessPendingAsync_WithNewRequestAfterAFailureInTheSameCycle_ShouldDeleteWithoutQueueingAnotherEmail()
    {
        // Arrange — pedido anterior falhou depois de enfileirar o e-mail deste ciclo
        _requests.GetByUserIdAsync(UserId).Returns(new[]
        {
            new InactiveAccountDeletionRequest
            {
                Id = OtherRequestId,
                UserId = UserId,
                Status = InactiveAccountDeletionRequestStatus.Failed,
                DeletedEmailQueuedAt = Now.AddHours(-1),
            },
            Request(),
        });
        Claim(Request());

        // Act
        var summary = await _service.ProcessPendingAsync(Now, Settings, CancellationToken.None);

        // Assert
        Assert.Equal(1, summary.Completed);
        await _emailOutbox.DidNotReceiveWithAnyArgs().EnqueueAsync(default, default, default!, default!);
        await _requests.DidNotReceive().MarkDeletedEmailQueuedAsync(Arg.Any<string>(), Arg.Any<DateTime>());
        await _accountDeletion.Received(1).DeleteUserAccountAsAdminAsync(UserId);
    }

    [Fact]
    public async Task ProcessPendingAsync_WithEmailFromARequestOfAnEarlierCycle_ShouldQueueTheEmailAgain()
    {
        // Arrange — o e-mail anterior é de antes do aviso final do ciclo atual
        _requests.GetByUserIdAsync(UserId).Returns(new[]
        {
            new InactiveAccountDeletionRequest
            {
                Id = OtherRequestId,
                UserId = UserId,
                Status = InactiveAccountDeletionRequestStatus.Failed,
                DeletedEmailQueuedAt = FinalNoticeSentAt.AddDays(-1),
            },
        });
        Claim(Request());

        // Act
        await _service.ProcessPendingAsync(Now, Settings, CancellationToken.None);

        // Assert
        await _emailOutbox.Received(1).EnqueueAsync(
            EmailType.InactiveAccountDeleted, null, UserEmail, Arg.Any<IReadOnlyDictionary<string, string>>());
    }

    [Fact]
    public async Task ProcessPendingAsync_WithRequestResumedAfterTheEmail_ShouldNotQueueItAgain()
    {
        // Arrange — execução retomada (pedido preso devolvido) que já tinha enfileirado o e-mail
        Claim(Request(deletedEmailQueuedAt: Now.AddMinutes(-15)));

        // Act
        var summary = await _service.ProcessPendingAsync(Now, Settings, CancellationToken.None);

        // Assert
        Assert.Equal(1, summary.Completed);
        await _emailOutbox.DidNotReceiveWithAnyArgs().EnqueueAsync(default, default, default!, default!);
        await _requests.DidNotReceive().GetByUserIdAsync(Arg.Any<string>());
    }

    [Fact]
    public async Task ProcessPendingAsync_WhenTheEmailCannotBeQueued_ShouldFailBeforeDeleting()
    {
        // Arrange
        _emailOutbox.EnqueueAsync(Arg.Any<EmailType>(), Arg.Any<string?>(), Arg.Any<string>(), Arg.Any<IReadOnlyDictionary<string, string>>())
            .ThrowsAsync(new TimeoutException());
        Claim(Request());

        // Act
        var summary = await _service.ProcessPendingAsync(Now, Settings, CancellationToken.None);

        // Assert
        Assert.Equal(1, summary.Failed);
        await _requests.Received(1).FailAsync(RequestId, nameof(TimeoutException), Now);
        await _requests.DidNotReceive().MarkDeletedEmailQueuedAsync(Arg.Any<string>(), Arg.Any<DateTime>());
        await _accountDeletion.DidNotReceive().DeleteUserAccountAsAdminAsync(Arg.Any<string>());
    }

    [Fact]
    public async Task ProcessPendingAsync_WhenUserDisappearsBeforeTheDeletion_ShouldCancelAsUserNotFound()
    {
        // Arrange — excluído pelo próprio perfil entre a verificação e a exclusão
        _accountDeletion.DeleteUserAccountAsAdminAsync(UserId).ThrowsAsync(new KeyNotFoundException("Usuário não encontrado"));
        Claim(Request());

        // Act
        var summary = await _service.ProcessPendingAsync(Now, Settings, CancellationToken.None);

        // Assert
        Assert.Equal(1, summary.Cancelled);
        await _requests.Received(1).CancelAsync(RequestId, "UserNotFound", Now);
        await _requests.DidNotReceive().FailAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<DateTime>());
    }

    [Fact]
    public async Task ProcessPendingAsync_WhenRecordingTheFailureAlsoFails_ShouldNotThrowAndLeaveTheRequestForTheStuckRelease()
    {
        // Arrange
        _accountDeletion.DeleteUserAccountAsAdminAsync(UserId).ThrowsAsync(new InvalidOperationException());
        _requests.FailAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<DateTime>()).ThrowsAsync(new TimeoutException());
        Claim(Request());

        // Act
        var summary = await _service.ProcessPendingAsync(Now, Settings, CancellationToken.None);

        // Assert
        Assert.Equal(0, summary.Failed);
        Assert.Equal(0, summary.Completed);
    }

    [Fact]
    public async Task ProcessPendingAsync_ShouldReleaseStuckRequestsWithTheFixedRulesAndRecordAWarning()
    {
        // Arrange
        _requests.ReleaseStuckAsync(Arg.Any<DateTime>(), Arg.Any<int>(), Arg.Any<string>(), Arg.Any<DateTime>())
            .Returns(new InactiveAccountDeletionStuckRelease(Requeued: 1, Failed: 1));

        // Act
        var summary = await _service.ProcessPendingAsync(Now, Settings, CancellationToken.None);

        // Assert
        Assert.Equal(1, summary.Recovered);
        Assert.Equal(1, summary.FailedStuck);
        await _requests.Received(1).ReleaseStuckAsync(
            Now.AddMinutes(-10), 3, InactiveAccountDeletionProcessingService.StuckErrorType, Now);
        _processLogger.Received(1).AddWarning(
            "Pedidos de exclusão presos em execução liberados", Arg.Any<Dictionary<string, object?>?>());
    }

    [Fact]
    public async Task ProcessPendingAsync_ShouldProcessOneRequestAtATimeUpToTheCycleLimit()
    {
        // Arrange
        var settings = new InactiveAccountDeletionProcessingSettings { MaxRequestsPerCycle = 2 };
        _requests.ClaimNextAsync(Now).Returns(Request(), Request(), Request());

        // Act
        var summary = await _service.ProcessPendingAsync(Now, settings, CancellationToken.None);

        // Assert
        Assert.Equal(2, summary.Completed);
        await _requests.Received(2).ClaimNextAsync(Now);
    }

    [Fact]
    public async Task ProcessPendingAsync_ShouldNotWriteEmailOrNameInLogsOrProcessSteps()
    {
        // Arrange
        Claim(Request());

        // Act
        await _service.ProcessPendingAsync(Now, Settings, CancellationToken.None);

        // Assert
        Assert.NotEmpty(_logger.Entries);
        AssertNoPersonalData();
        Assert.Contains(_processData, d => d.TryGetValue("totalDeleted", out var total) && Equals(total, 12L));
    }

    [Fact]
    public async Task HasPendingWorkAsync_WithPendingRequest_ShouldReturnTrueWithoutLookingForStuckOnes()
    {
        // Arrange
        _requests.AnyPendingAsync().Returns(true);

        // Act
        var result = await _service.HasPendingWorkAsync(Now, Settings);

        // Assert
        Assert.True(result);
        await _requests.DidNotReceive().AnyStuckAsync(Arg.Any<DateTime>());
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task HasPendingWorkAsync_WithoutPendingRequest_ShouldDependOnStuckOnes(bool anyStuck, bool expected)
    {
        // Arrange
        _requests.AnyPendingAsync().Returns(false);
        _requests.AnyStuckAsync(Now.AddMinutes(-10)).Returns(anyStuck);

        // Act
        var result = await _service.HasPendingWorkAsync(Now, Settings);

        // Assert
        Assert.Equal(expected, result);
    }

    private static InactiveAccountDeletionRequest Request(string userId = UserId, DateTime? deletedEmailQueuedAt = null) => new()
    {
        Id = RequestId,
        UserId = userId,
        RequestedBy = "admin",
        Reason = "Conta inativa há mais de 75 dias",
        Status = InactiveAccountDeletionRequestStatus.Processing,
        Attempts = 1,
        StartedAt = Now,
        DeletedEmailQueuedAt = deletedEmailQueuedAt,
    };

    private void Claim(InactiveAccountDeletionRequest request)
        => _requests.ClaimNextAsync(Now).Returns(request, (InactiveAccountDeletionRequest?)null);

    private void ArrangePresence(DateTime lastAccessAt)
        => _presences.GetByUserIdAsync(UserId).Returns(new[]
        {
            new UserPresence { UserId = UserId, LastAccessAt = lastAccessAt },
        });

    private void ArrangeFinalNotice(DateTime? deletionEligibleAt = null)
        => _notices.GetByUserIdAsync(UserId).Returns(new[]
        {
            new UserInactivityNotice
            {
                UserId = UserId,
                CycleAccessAt = CycleAccessAt,
                FinalNoticeSentAt = FinalNoticeSentAt,
                DeletionEligibleAt = deletionEligibleAt ?? DeletionEligibleAt,
            },
        });

    private async Task AssertNothingSentOrDeletedAsync()
    {
        await _emailOutbox.DidNotReceiveWithAnyArgs().EnqueueAsync(default, default, default!, default!);
        await _accountDeletion.DidNotReceive().DeleteUserAccountAsAdminAsync(Arg.Any<string>());
        await _requests.DidNotReceive().CompleteAsync(
            Arg.Any<string>(), Arg.Any<IReadOnlyDictionary<string, long>>(), Arg.Any<long>(), Arg.Any<DateTime>());
    }

    private void AssertNoPersonalData()
    {
        foreach (var entry in _logger.Entries)
        {
            Assert.DoesNotContain(UserEmail, entry);
            Assert.DoesNotContain(UserName, entry);
        }

        foreach (var value in _processData.SelectMany(d => d.Values))
        {
            var text = value?.ToString() ?? string.Empty;
            Assert.DoesNotContain(UserEmail, text);
            Assert.DoesNotContain(UserName, text);
        }
    }

    /// <summary>Logger que guarda todas as mensagens formatadas.</summary>
    private sealed class ListLogger<T> : ILogger<T>
    {
        public List<string> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => NullLogger.Instance.BeginScope(state);

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Entries.Add(formatter(state, exception));
    }
}
