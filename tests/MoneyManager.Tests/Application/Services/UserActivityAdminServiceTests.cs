using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.Services;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Interfaces;
using NSubstitute;
using Xunit;

namespace MoneyManager.Tests.Application.Services;

public class UserActivityAdminServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 7, 15, 0, 0, TimeSpan.Zero);
    private static readonly DateTime NowUtc = Now.UtcDateTime;

    // Faixas de último acesso; "aviso final enviado" não depende do acesso e é testada à parte
    private static readonly string[] AllRanges =
    [
        UserActivityAdminService.RangeLast30,
        UserActivityAdminService.Range30To45,
        UserActivityAdminService.Range45To60,
        UserActivityAdminService.RangeOver60,
        UserActivityAdminService.RangeNoRecord,
    ];

    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly IUserPresenceRepository _presences = Substitute.For<IUserPresenceRepository>();
    private readonly ISubscriptionRepository _subscriptions = Substitute.For<ISubscriptionRepository>();
    private readonly UserActivityAdminService _service;

    private UserActivityAdminFilter? _receivedFilter;
    private UserActivitySummaryLimits? _receivedLimits;
    private int _receivedSkip;
    private int _receivedLimit;

    public UserActivityAdminServiceTests()
    {
        _unitOfWork.UserPresences.Returns(_presences);
        _unitOfWork.Subscriptions.Returns(_subscriptions);
        ArrangePage(new UserActivityAdminPage());
        _service = new UserActivityAdminService(_unitOfWork, new FixedTimeProvider(Now));
    }

    // --- Faixas ---

    [Theory]
    [InlineData(0, "last30")]
    [InlineData(29.9, "last30")]
    [InlineData(30, "last30")]
    [InlineData(30.001, "30to45")]
    [InlineData(44.9, "30to45")]
    [InlineData(45, "30to45")]
    [InlineData(45.001, "45to60")]
    [InlineData(60, "45to60")]
    [InlineData(60.001, "over60")]
    [InlineData(400, "over60")]
    public void BuildFilter_EachLastAccess_ShouldFallInExactlyOneRange(double daysAgo, string expectedRange)
    {
        // Arrange
        var lastAccess = NowUtc.AddDays(-daysAgo);

        // Act
        var matching = AllRanges.Where(range => Matches(UserActivityAdminService.BuildFilter(range, null, NowUtc), lastAccess)).ToList();

        // Assert — limites exatos de 30, 45 e 60 dias em uma só faixa, sem sobreposição
        Assert.Equal([expectedRange], matching);
    }

    [Fact]
    public void BuildFilter_WithoutPresence_ShouldMatchOnlyNoRecord()
    {
        // Act
        var matching = AllRanges.Where(range => Matches(UserActivityAdminService.BuildFilter(range, null, NowUtc), null)).ToList();

        // Assert
        Assert.Equal([UserActivityAdminService.RangeNoRecord], matching);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("all")]
    public void BuildFilter_All_ShouldNotFilterByPresenceOrDate(string? range)
    {
        // Act
        var filter = UserActivityAdminService.BuildFilter(range, "ana", NowUtc);

        // Assert
        Assert.False(filter.OnlyWithoutPresence);
        Assert.False(filter.OnlyFinalNoticeSent);
        Assert.Null(filter.LastAccessFromUtc);
        Assert.Null(filter.LastAccessBeforeUtc);
        Assert.Equal("ana", filter.Search);
    }

    [Fact]
    public void BuildFilter_FinalNoticeSent_ShouldFilterOnlyByTheNoticeAndKeepSearch()
    {
        // Act
        var filter = UserActivityAdminService.BuildFilter("finalNoticeSent", "ana", NowUtc);

        // Assert — sem limites de acesso: quem recebeu o aviso final pode ter qualquer último acesso
        Assert.True(filter.OnlyFinalNoticeSent);
        Assert.False(filter.OnlyWithoutPresence);
        Assert.Null(filter.LastAccessFromUtc);
        Assert.Null(filter.LastAccessBeforeUtc);
        Assert.Equal("ana", filter.Search);
    }

    [Theory]
    [InlineData("all")]
    [InlineData("last30")]
    [InlineData("30to45")]
    [InlineData("45to60")]
    [InlineData("over60")]
    [InlineData("noRecord")]
    public void BuildFilter_ExistingRanges_ShouldNotFilterByFinalNotice(string range)
    {
        Assert.False(UserActivityAdminService.BuildFilter(range, null, NowUtc).OnlyFinalNoticeSent);
    }

    [Fact]
    public void BuildFilter_WithUnknownRange_ShouldThrow()
    {
        Assert.Throws<ArgumentException>(() => UserActivityAdminService.BuildFilter("over45", null, NowUtc));
    }

    [Fact]
    public void BuildSummaryLimits_ShouldMatchTheRangeLimits()
    {
        // Act
        var limits = UserActivityAdminService.BuildSummaryLimits(NowUtc);

        // Assert — "mais de 45" = 45 a 60 + mais de 60; "últimos 30" = faixa últimos 30
        Assert.Equal(NowUtc.AddDays(-7), limits.Last7DaysFromUtc);
        Assert.Equal(UserActivityAdminService.BuildFilter("last30", null, NowUtc).LastAccessFromUtc, limits.Last30DaysFromUtc);
        Assert.Equal(UserActivityAdminService.BuildFilter("45to60", null, NowUtc).LastAccessBeforeUtc, limits.Over45DaysBeforeUtc);
        Assert.Equal(UserActivityAdminService.BuildFilter("over60", null, NowUtc).LastAccessBeforeUtc, limits.Over60DaysBeforeUtc);
    }

    // --- Dias sem acesso ---

    [Theory]
    [InlineData(0, 0)]
    [InlineData(0.99, 0)]
    [InlineData(1, 1)]
    [InlineData(45.5, 45)]
    [InlineData(-0.1, 0)]
    public void DaysWithoutAccess_ShouldCountWhole24HourPeriods(double daysAgo, int expected)
    {
        Assert.Equal(expected, UserActivityAdminService.DaysWithoutAccess(NowUtc.AddDays(-daysAgo), NowUtc));
    }

    // --- Listagem ---

    [Fact]
    public async Task GetUserActivityAsync_ShouldPassRangeSearchAndPagingToRepository()
    {
        // Act
        await _service.GetUserActivityAsync(new UserActivityListRequestDto
        {
            Range = "45to60",
            Search = "  ana@  ",
            Page = 3,
            PageSize = 10,
        });

        // Assert
        Assert.Equal(NowUtc.AddDays(-60), _receivedFilter!.LastAccessFromUtc);
        Assert.Equal(NowUtc.AddDays(-45), _receivedFilter.LastAccessBeforeUtc);
        Assert.Equal("ana@", _receivedFilter.Search);
        Assert.Equal(NowUtc.AddDays(-7), _receivedLimits!.Last7DaysFromUtc);
        Assert.Equal(20, _receivedSkip);
        Assert.Equal(10, _receivedLimit);
    }

    [Fact]
    public async Task GetUserActivityAsync_FinalNoticeSent_ShouldPassTheFilterAndPaging()
    {
        // Act
        await _service.GetUserActivityAsync(new UserActivityListRequestDto
        {
            Range = "finalNoticeSent",
            Page = 2,
            PageSize = 25,
        });

        // Assert
        Assert.True(_receivedFilter!.OnlyFinalNoticeSent);
        Assert.Equal(25, _receivedSkip);
        Assert.Equal(25, _receivedLimit);
    }

    [Fact]
    public async Task GetUserActivityAsync_WithNoticesOfCurrentCycle_ShouldMapNoticeDatesAndPreference()
    {
        // Arrange — datas já filtradas pelo ciclo atual no repositório
        var reminderAt = NowUtc.AddDays(-15);
        var finalAt = NowUtc.AddDays(-2);
        var deletionAt = finalAt.AddDays(15);
        var disabledAt = NowUtc.AddDays(-20);
        ArrangePage(Page(new UserActivityAdminRecord
        {
            UserId = "u3",
            Name = "Carla",
            Email = "u3@exemplo.com",
            UserCreatedAt = NowUtc.AddDays(-200),
            Presence = new UserPresence { UserId = "u3", LastAccessAt = NowUtc.AddDays(-62) },
            ReminderSentAt = reminderAt,
            FinalNoticeSentAt = finalAt,
            DeletionEligibleAt = deletionAt,
            InactivityRemindersDisabledAt = disabledAt,
        }));

        // Act
        var result = await _service.GetUserActivityAsync(new UserActivityListRequestDto());

        // Assert
        var item = Assert.Single(result.Items);
        Assert.Equal(reminderAt, item.ReminderSentAt);
        Assert.Equal(finalAt, item.FinalNoticeSentAt);
        Assert.Equal(deletionAt, item.DeletionEligibleAt);
        Assert.Equal(disabledAt, item.InactivityRemindersDisabledAt);
    }

    [Fact]
    public async Task GetUserActivityAsync_WithPresence_ShouldMapCountersDatesPlatformAndDaysWithoutAccess()
    {
        // Arrange
        var lastAccess = NowUtc.AddDays(-46).AddHours(-3);
        var presence = new UserPresence
        {
            UserId = "u1",
            LoginCount = 12,
            ActiveDaysCount = 8,
            FirstLoginAt = NowUtc.AddDays(-100),
            LastLoginAt = NowUtc.AddDays(-50),
            LastAccessAt = lastAccess,
            LastPlatform = UserPlatform.Mobile,
        };
        ArrangePage(Page(Record("u1", name: "ana", fullName: "Ana Souza", presence: presence)));
        _subscriptions.GetByUserIdAsync("u1").Returns(new Subscription
        {
            UserId = "u1",
            Plan = PlanType.Premium,
            Status = SubscriptionStatus.Active,
        });

        // Act
        var result = await _service.GetUserActivityAsync(new UserActivityListRequestDto());

        // Assert
        var item = Assert.Single(result.Items);
        Assert.Equal("Ana Souza", item.DisplayName);
        Assert.True(item.HasPresence);
        Assert.Equal(12, item.LoginCount);
        Assert.Equal(8, item.ActiveDaysCount);
        Assert.Equal(presence.FirstLoginAt, item.FirstLoginAt);
        Assert.Equal(presence.LastLoginAt, item.LastLoginAt);
        Assert.Equal(lastAccess, item.LastAccessAt);
        Assert.Equal("Mobile", item.LastPlatform);
        Assert.Equal(46, item.DaysWithoutAccess);
        Assert.Equal("Premium", item.Plan);
        Assert.Equal("Active", item.SubscriptionStatus);
        Assert.True(item.IsPremiumActive);
    }

    [Fact]
    public async Task GetUserActivityAsync_WithoutPresenceAndSubscription_ShouldLeaveCountersEmptyAndUseFreePlan()
    {
        // Arrange
        ArrangePage(Page(Record("u2", name: "Bruno", fullName: "   ")));
        var oldestPresence = new DateTime(2026, 12, 8, 3, 0, 0, DateTimeKind.Utc);
        _presences.GetOldestPresenceCreatedAtAsync().Returns(oldestPresence);

        // Act
        var result = await _service.GetUserActivityAsync(new UserActivityListRequestDto());

        // Assert — nome do cadastro quando o nome completo está vazio
        var item = Assert.Single(result.Items);
        Assert.Equal("Bruno", item.DisplayName);
        Assert.False(item.HasPresence);
        Assert.Null(item.LoginCount);
        Assert.Null(item.ActiveDaysCount);
        Assert.Null(item.FirstLoginAt);
        Assert.Null(item.LastLoginAt);
        Assert.Null(item.LastAccessAt);
        Assert.Null(item.LastPlatform);
        Assert.Null(item.DaysWithoutAccess);
        Assert.Equal("Free", item.Plan);
        Assert.Equal("Expired", item.SubscriptionStatus);
        Assert.False(item.IsPremiumActive);
        Assert.Equal(oldestPresence, result.NoRecordSince);
        // Sem avisos de ausência e com os lembretes ativos
        Assert.Null(item.ReminderSentAt);
        Assert.Null(item.FinalNoticeSentAt);
        Assert.Null(item.DeletionEligibleAt);
        Assert.Null(item.InactivityRemindersDisabledAt);
    }

    [Fact]
    public async Task GetUserActivityAsync_WithoutAnyPresenceInDatabase_ShouldLeaveNoRecordSinceEmpty()
    {
        // Arrange
        _presences.GetOldestPresenceCreatedAtAsync().Returns((DateTime?)null);

        // Act
        var result = await _service.GetUserActivityAsync(new UserActivityListRequestDto());

        // Assert
        Assert.Null(result.NoRecordSince);
    }

    [Fact]
    public async Task GetUserActivityAsync_ShouldReturnTotalsAndSummaryFromRepository()
    {
        // Arrange — página além do fim: lista vazia com o total correto
        ArrangePage(new UserActivityAdminPage
        {
            Items = [],
            Total = 42,
            Summary = new UserActivityAdminSummary
            {
                Total = 50, Last7Days = 10, Last30Days = 20, Over45Days = 9, Over60Days = 4, WithoutPresence = 8,
            },
        });

        // Act
        var result = await _service.GetUserActivityAsync(new UserActivityListRequestDto { Page = 9, PageSize = 20 });

        // Assert
        Assert.Empty(result.Items);
        Assert.Equal(42, result.TotalCount);
        Assert.Equal(9, result.Page);
        Assert.Equal(20, result.PageSize);
        Assert.Equal(3, result.TotalPages);
        Assert.Equal(50, result.Summary.TotalUsers);
        Assert.Equal(10, result.Summary.AccessedLast7Days);
        Assert.Equal(20, result.Summary.AccessedLast30Days);
        Assert.Equal(9, result.Summary.WithoutAccessOver45Days);
        Assert.Equal(4, result.Summary.WithoutAccessOver60Days);
        Assert.Equal(8, result.Summary.WithoutRecord);
    }

    // Reproduz em memória a semântica do filtro no repositório
    // --- Situação para a exclusão por inatividade (especificação 015) ---

    [Theory]
    [InlineData(-5, "Eligible")]
    [InlineData(0, "Eligible")]
    [InlineData(3, "GracePeriodNotOver")]
    public async Task GetUserActivityAsync_WithFinalNoticeInCycle_ShouldMapEligibilityByDeletionDate(
        int deletionInDays, string expected)
    {
        // Arrange
        ArrangePage(Page(WithNotice("u1", finalNoticeSentAt: NowUtc.AddDays(-20), deletionEligibleAt: NowUtc.AddDays(deletionInDays))));

        // Act
        var result = await _service.GetUserActivityAsync(new UserActivityListRequestDto());

        // Assert
        Assert.Equal(expected, Assert.Single(result.Items).DeletionEligibility);
    }

    [Fact]
    public async Task GetUserActivityAsync_WithoutFinalNotice_ShouldMapFinalNoticeNotSent()
    {
        // Arrange
        ArrangePage(Page(Record("u1", name: "ana")));

        // Act
        var result = await _service.GetUserActivityAsync(new UserActivityListRequestDto());

        // Assert
        Assert.Equal("FinalNoticeNotSent", Assert.Single(result.Items).DeletionEligibility);
    }

    [Fact]
    public async Task GetUserActivityAsync_WithLatestDeletionRequest_ShouldMapItsStatusWithoutTheReason()
    {
        // Arrange
        var requestedAt = NowUtc.AddHours(-2);
        var finishedAt = NowUtc.AddHours(-1);
        var record = Record("u1", name: "ana");
        ArrangePage(Page(new UserActivityAdminRecord
        {
            UserId = record.UserId,
            Name = record.Name,
            Email = record.Email,
            UserCreatedAt = record.UserCreatedAt,
            LatestDeletionRequest = new UserActivityDeletionRequestRecord
            {
                Status = InactiveAccountDeletionRequestStatus.Cancelled,
                RequestedAt = requestedAt,
                FinishedAt = finishedAt,
                CancelReason = "ReturnedAfterNotice",
            },
        }, Record("u2", name: "bia")));

        // Act
        var result = await _service.GetUserActivityAsync(new UserActivityListRequestDto());

        // Assert
        var items = result.Items.ToList();
        var status = items[0].DeletionRequestStatus;
        Assert.NotNull(status);
        Assert.Equal("Cancelled", status!.Status);
        Assert.Equal(requestedAt, status.RequestedAt);
        Assert.Equal(finishedAt, status.FinishedAt);
        Assert.Equal("ReturnedAfterNotice", status.CancelReason);
        Assert.Null(status.ErrorType);
        Assert.Null(items[1].DeletionRequestStatus);
    }

    [Fact]
    public async Task GetUserActivityAsync_WithNoticeFromPreviousCycle_ShouldMapReturnedAfterNotice()
    {
        // Arrange — o pipeline já removeu as datas antigas e só sinaliza o aviso anterior
        ArrangePage(Page(new UserActivityAdminRecord
        {
            UserId = "u1",
            Name = "ana",
            Presence = new UserPresence { UserId = "u1", LastAccessAt = NowUtc.AddDays(-1) },
            NoticeFromPreviousCycle = true,
        }));

        // Act
        var result = await _service.GetUserActivityAsync(new UserActivityListRequestDto());

        // Assert
        Assert.Equal("ReturnedAfterNotice", Assert.Single(result.Items).DeletionEligibility);
    }

    [Theory]
    [InlineData(SubscriptionStatus.Trial, "PremiumActive")]
    [InlineData(SubscriptionStatus.Active, "PremiumActive")]
    [InlineData(SubscriptionStatus.PastDue, "PremiumActive")]
    [InlineData(SubscriptionStatus.Expired, "Eligible")]
    [InlineData(SubscriptionStatus.Cancelled, "Eligible")]
    public async Task GetUserActivityAsync_WithPremiumSubscription_ShouldBlockOnlyWhileInForce(
        SubscriptionStatus status, string expected)
    {
        // Arrange
        ArrangePage(Page(WithNotice("u1", finalNoticeSentAt: NowUtc.AddDays(-20), deletionEligibleAt: NowUtc.AddDays(-5))));
        _subscriptions.GetByUserIdAsync("u1").Returns(new Subscription { UserId = "u1", Plan = PlanType.Premium, Status = status });

        // Act
        var result = await _service.GetUserActivityAsync(new UserActivityListRequestDto());

        // Assert
        Assert.Equal(expected, Assert.Single(result.Items).DeletionEligibility);
    }

    public static TheoryData<string> DeletionScenarios() => new()
    {
        "eligible", "eligibleWithoutPresence", "grace", "noNotice", "reminderOnly", "returnedAfterFinal",
        "returnedAfterReminder", "previousCycleWithoutDates", "finalWithoutDate", "premium",
    };

    [Theory]
    [MemberData(nameof(DeletionScenarios))]
    public void EvaluateDeletion_ShouldMatchTheDetailEndpointForTheSameUser(string scenario)
    {
        // Arrange — as mesmas entidades vistas pelo detalhe (regra sobre as entidades) e pela
        // listagem (registro como o pipeline devolve: datas só do ciclo atual e o sinal do anterior)
        var (presence, notice, subscription) = BuildScenario(scenario);
        var reference = InactiveAccountDeletionPolicy.ResolveReference(presence, notice, NowUtc.AddDays(-300));
        var sameCycle = notice is not null && reference is { } r && notice.IsSameCycle(r);
        var record = new UserActivityAdminRecord
        {
            UserId = "u1",
            Presence = presence,
            ReminderSentAt = sameCycle ? notice!.ReminderSentAt : null,
            FinalNoticeSentAt = sameCycle ? notice!.FinalNoticeSentAt : null,
            DeletionEligibleAt = sameCycle ? notice!.DeletionEligibleAt : null,
            NoticeFromPreviousCycle = notice is not null && !sameCycle
                && (notice.ReminderSentAt.HasValue || notice.FinalNoticeSentAt.HasValue),
        };
        var user = new User { Id = "u1" };

        // Act
        var fromDetail = InactiveAccountDeletionPolicy.Evaluate(user, reference, notice, subscription, NowUtc);
        var fromListing = UserActivityAdminService.EvaluateDeletion(record, subscription, NowUtc);

        // Assert
        Assert.Equal(fromDetail, fromListing);
    }

    private static (UserPresence? Presence, UserInactivityNotice? Notice, Subscription? Subscription) BuildScenario(string scenario)
    {
        var cycle = NowUtc.AddDays(-80);
        UserPresence Presence(DateTime lastAccess) => new() { UserId = "u1", LastAccessAt = lastAccess };
        UserInactivityNotice Notice(DateTime? reminder, DateTime? final, DateTime? deletion) => new()
        {
            UserId = "u1",
            CycleAccessAt = cycle,
            ReminderSentAt = reminder,
            FinalNoticeSentAt = final,
            DeletionEligibleAt = deletion,
        };
        var finalNotice = Notice(NowUtc.AddDays(-35), NowUtc.AddDays(-20), NowUtc.AddDays(-5));

        return scenario switch
        {
            "eligible" => (Presence(cycle), finalNotice, null),
            "eligibleWithoutPresence" => (null, finalNotice, null),
            "grace" => (Presence(cycle), Notice(null, NowUtc.AddDays(-10), NowUtc.AddDays(5)), null),
            "noNotice" => (Presence(cycle), null, null),
            "reminderOnly" => (Presence(cycle), Notice(NowUtc.AddDays(-35), null, null), null),
            "returnedAfterFinal" => (Presence(NowUtc.AddDays(-1)), finalNotice, null),
            "returnedAfterReminder" => (Presence(NowUtc.AddDays(-1)), Notice(NowUtc.AddDays(-35), null, null), null),
            "previousCycleWithoutDates" => (Presence(NowUtc.AddDays(-1)), Notice(null, null, null), null),
            "finalWithoutDate" => (Presence(cycle), Notice(null, NowUtc.AddDays(-20), null), null),
            "premium" => (Presence(cycle), finalNotice,
                new Subscription { UserId = "u1", Plan = PlanType.Premium, Status = SubscriptionStatus.Active }),
            _ => throw new ArgumentOutOfRangeException(nameof(scenario)),
        };
    }

    private static UserActivityAdminRecord WithNotice(string userId, DateTime finalNoticeSentAt, DateTime deletionEligibleAt) => new()
    {
        UserId = userId,
        Name = "ana",
        Presence = new UserPresence { UserId = userId, LastAccessAt = NowUtc.AddDays(-80) },
        FinalNoticeSentAt = finalNoticeSentAt,
        DeletionEligibleAt = deletionEligibleAt,
    };

    private static bool Matches(UserActivityAdminFilter filter, DateTime? lastAccess)
    {
        if (filter.OnlyWithoutPresence)
            return lastAccess is null;
        if (filter.LastAccessFromUtc is null && filter.LastAccessBeforeUtc is null)
            return true;
        if (lastAccess is not { } value)
            return false;
        return (filter.LastAccessFromUtc is not { } from || value >= from)
            && (filter.LastAccessBeforeUtc is not { } before || value < before);
    }

    private void ArrangePage(UserActivityAdminPage page)
    {
        _presences
            .GetUserActivityForAdminAsync(default!, default!, default, default)
            .ReturnsForAnyArgs(ci =>
            {
                _receivedFilter = ci.ArgAt<UserActivityAdminFilter>(0);
                _receivedLimits = ci.ArgAt<UserActivitySummaryLimits>(1);
                _receivedSkip = ci.ArgAt<int>(2);
                _receivedLimit = ci.ArgAt<int>(3);
                return page;
            });
    }

    private static UserActivityAdminPage Page(params UserActivityAdminRecord[] records)
        => new() { Items = records, Total = records.Length };

    private static UserActivityAdminRecord Record(string userId, string name, string? fullName = null, UserPresence? presence = null)
        => new()
        {
            UserId = userId,
            Name = name,
            FullName = fullName,
            Email = $"{userId}@exemplo.com",
            UserCreatedAt = NowUtc.AddDays(-200),
            Presence = presence,
        };
}
