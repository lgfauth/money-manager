using MoneyManager.Application.Services;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using Xunit;

namespace MoneyManager.Tests.Application.Services;

public class InactiveAccountDeletionPolicyTests
{
    private static readonly DateTime NowUtc = new(2026, 12, 8, 15, 0, 0, DateTimeKind.Utc);

    // Ciclo típico: último acesso há 80 dias, aviso final há 20 dias, exclusão liberada há 5 dias
    private static readonly DateTime CycleAccessAt = NowUtc.AddDays(-80);
    private static readonly DateTime FinalNoticeSentAt = NowUtc.AddDays(-20);
    private static readonly DateTime DeletionEligibleAt = NowUtc.AddDays(-5);

    // --- Evaluate ---

    [Fact]
    public void Evaluate_WithFinalNoticeInCycleAndGracePeriodOver_ShouldBeEligible()
    {
        // Act
        var decision = InactiveAccountDeletionPolicy.Evaluate(
            ActiveUser(), CycleAccessAt, FinalNotice(), subscription: null, NowUtc);

        // Assert
        Assert.Equal(InactiveAccountDeletionEligibility.Eligible, decision.Eligibility);
        Assert.True(decision.IsEligible);
        Assert.Equal(DeletionEligibleAt, decision.DeletionEligibleAt);
    }

    [Fact]
    public void Evaluate_WhenUserIsNull_ShouldReturnUserNotFound()
    {
        // Act
        var decision = InactiveAccountDeletionPolicy.Evaluate(
            user: null, CycleAccessAt, FinalNotice(), subscription: null, NowUtc);

        // Assert
        Assert.Equal(InactiveAccountDeletionEligibility.UserNotFound, decision.Eligibility);
        Assert.False(decision.IsEligible);
        Assert.Null(decision.DeletionEligibleAt);
    }

    [Fact]
    public void Evaluate_WhenUserIsDeleted_ShouldReturnUserNotFound()
    {
        // Arrange
        var user = ActiveUser();
        user.IsDeleted = true;

        // Act
        var decision = InactiveAccountDeletionPolicy.Evaluate(user, CycleAccessAt, FinalNotice(), null, NowUtc);

        // Assert
        Assert.Equal(InactiveAccountDeletionEligibility.UserNotFound, decision.Eligibility);
    }

    [Theory]
    [InlineData(SubscriptionStatus.Trial)]
    [InlineData(SubscriptionStatus.Active)]
    [InlineData(SubscriptionStatus.PastDue)]
    public void Evaluate_WithPremiumInForce_ShouldReturnPremiumActive(SubscriptionStatus status)
    {
        // Arrange — mesmo com aviso final e prazo vencido
        var subscription = new Subscription { Plan = PlanType.Premium, Status = status };

        // Act
        var decision = InactiveAccountDeletionPolicy.Evaluate(ActiveUser(), CycleAccessAt, FinalNotice(), subscription, NowUtc);

        // Assert
        Assert.Equal(InactiveAccountDeletionEligibility.PremiumActive, decision.Eligibility);
        Assert.Null(decision.DeletionEligibleAt);
    }

    [Theory]
    [InlineData(SubscriptionStatus.Expired)]
    [InlineData(SubscriptionStatus.Cancelled)]
    public void Evaluate_WithPremiumExpiredOrCancelled_ShouldNotBlock(SubscriptionStatus status)
    {
        // Arrange
        var subscription = new Subscription { Plan = PlanType.Premium, Status = status };

        // Act
        var decision = InactiveAccountDeletionPolicy.Evaluate(ActiveUser(), CycleAccessAt, FinalNotice(), subscription, NowUtc);

        // Assert
        Assert.Equal(InactiveAccountDeletionEligibility.Eligible, decision.Eligibility);
    }

    [Fact]
    public void Evaluate_WithFreePlanSubscription_ShouldNotBlock()
    {
        // Arrange — plano gratuito em trial não é premium
        var subscription = new Subscription { Plan = PlanType.Free, Status = SubscriptionStatus.Trial };

        // Act
        var decision = InactiveAccountDeletionPolicy.Evaluate(ActiveUser(), CycleAccessAt, FinalNotice(), subscription, NowUtc);

        // Assert
        Assert.Equal(InactiveAccountDeletionEligibility.Eligible, decision.Eligibility);
    }

    [Fact]
    public void Evaluate_WithDeletedPremiumSubscription_ShouldNotBlock()
    {
        // Arrange
        var subscription = new Subscription { Plan = PlanType.Premium, Status = SubscriptionStatus.Active, IsDeleted = true };

        // Act
        var decision = InactiveAccountDeletionPolicy.Evaluate(ActiveUser(), CycleAccessAt, FinalNotice(), subscription, NowUtc);

        // Assert
        Assert.Equal(InactiveAccountDeletionEligibility.Eligible, decision.Eligibility);
    }

    [Fact]
    public void Evaluate_WithoutNotice_ShouldReturnFinalNoticeNotSent()
    {
        // Act
        var decision = InactiveAccountDeletionPolicy.Evaluate(ActiveUser(), CycleAccessAt, notice: null, null, NowUtc);

        // Assert
        Assert.Equal(InactiveAccountDeletionEligibility.FinalNoticeNotSent, decision.Eligibility);
    }

    [Fact]
    public void Evaluate_WithOnlyReminderInCycle_ShouldReturnFinalNoticeNotSent()
    {
        // Arrange
        var notice = new UserInactivityNotice { CycleAccessAt = CycleAccessAt, ReminderSentAt = NowUtc.AddDays(-35) };

        // Act
        var decision = InactiveAccountDeletionPolicy.Evaluate(ActiveUser(), CycleAccessAt, notice, null, NowUtc);

        // Assert
        Assert.Equal(InactiveAccountDeletionEligibility.FinalNoticeNotSent, decision.Eligibility);
        Assert.Null(decision.DeletionEligibleAt);
    }

    [Fact]
    public void Evaluate_WithFinalNoticeWithoutDeletionDate_ShouldReturnFinalNoticeNotSent()
    {
        // Arrange — o aviso e a data são gravados juntos; sem a data, o aviso não vale
        var notice = FinalNotice();
        notice.DeletionEligibleAt = null;

        // Act
        var decision = InactiveAccountDeletionPolicy.Evaluate(ActiveUser(), CycleAccessAt, notice, null, NowUtc);

        // Assert
        Assert.Equal(InactiveAccountDeletionEligibility.FinalNoticeNotSent, decision.Eligibility);
    }

    [Fact]
    public void Evaluate_WhenUserReturnedAfterFinalNotice_ShouldReturnReturnedAfterNotice()
    {
        // Arrange — acesso depois da referência do ciclo do aviso
        var reference = NowUtc.AddDays(-2);

        // Act
        var decision = InactiveAccountDeletionPolicy.Evaluate(ActiveUser(), reference, FinalNotice(), null, NowUtc);

        // Assert
        Assert.Equal(InactiveAccountDeletionEligibility.ReturnedAfterNotice, decision.Eligibility);
        Assert.Null(decision.DeletionEligibleAt);
    }

    [Fact]
    public void Evaluate_WhenUserReturnedAfterReminderOnly_ShouldReturnReturnedAfterNotice()
    {
        // Arrange
        var notice = new UserInactivityNotice { CycleAccessAt = CycleAccessAt, ReminderSentAt = NowUtc.AddDays(-35) };

        // Act
        var decision = InactiveAccountDeletionPolicy.Evaluate(ActiveUser(), NowUtc.AddDays(-1), notice, null, NowUtc);

        // Assert
        Assert.Equal(InactiveAccountDeletionEligibility.ReturnedAfterNotice, decision.Eligibility);
    }

    [Fact]
    public void Evaluate_WithPreviousCycleWithoutAnyNoticeDate_ShouldReturnFinalNoticeNotSent()
    {
        // Arrange — controle de um ciclo anterior cuja reserva foi desfeita
        var notice = new UserInactivityNotice { CycleAccessAt = CycleAccessAt };

        // Act
        var decision = InactiveAccountDeletionPolicy.Evaluate(ActiveUser(), NowUtc.AddDays(-1), notice, null, NowUtc);

        // Assert
        Assert.Equal(InactiveAccountDeletionEligibility.FinalNoticeNotSent, decision.Eligibility);
    }

    [Fact]
    public void Evaluate_WithReferenceEqualToCycle_ShouldConsiderSameCycle()
    {
        // Act — referência igual à do ciclo: não voltou a acessar
        var decision = InactiveAccountDeletionPolicy.Evaluate(ActiveUser(), CycleAccessAt, FinalNotice(), null, NowUtc);

        // Assert
        Assert.Equal(InactiveAccountDeletionEligibility.Eligible, decision.Eligibility);
    }

    [Fact]
    public void Evaluate_WithNoticeButNoReference_ShouldReturnFinalNoticeNotSent()
    {
        // Act
        var decision = InactiveAccountDeletionPolicy.Evaluate(ActiveUser(), referenceUtc: null, FinalNotice(), null, NowUtc);

        // Assert
        Assert.Equal(InactiveAccountDeletionEligibility.FinalNoticeNotSent, decision.Eligibility);
    }

    [Theory]
    [InlineData(-1, InactiveAccountDeletionEligibility.Eligible)]
    [InlineData(0, InactiveAccountDeletionEligibility.Eligible)]
    [InlineData(1, InactiveAccountDeletionEligibility.GracePeriodNotOver)]
    public void Evaluate_AtGracePeriodLimit_ShouldBeEligibleFromTheRecordedInstant(
        int eligibleAtSecondsFromNow, InactiveAccountDeletionEligibility expected)
    {
        // Arrange — prazo um segundo antes, exatamente agora e um segundo depois da consulta
        var notice = FinalNotice();
        notice.DeletionEligibleAt = NowUtc.AddSeconds(eligibleAtSecondsFromNow);

        // Act
        var decision = InactiveAccountDeletionPolicy.Evaluate(ActiveUser(), CycleAccessAt, notice, null, NowUtc);

        // Assert
        Assert.Equal(expected, decision.Eligibility);
        Assert.Equal(notice.DeletionEligibleAt, decision.DeletionEligibleAt);
    }

    [Fact]
    public void Evaluate_WithGracePeriodNotOver_ShouldReturnDeletionDate()
    {
        // Arrange
        var notice = FinalNotice();
        notice.DeletionEligibleAt = NowUtc.AddDays(3);

        // Act
        var decision = InactiveAccountDeletionPolicy.Evaluate(ActiveUser(), CycleAccessAt, notice, null, NowUtc);

        // Assert
        Assert.Equal(InactiveAccountDeletionEligibility.GracePeriodNotOver, decision.Eligibility);
        Assert.Equal(NowUtc.AddDays(3), decision.DeletionEligibleAt);
    }

    // --- Evaluate (fatos) e BuildFacts ---

    [Fact]
    public void Evaluate_WithFacts_ShouldFollowTheSameOrderOfChecks()
    {
        // Arrange — tudo bloqueando ao mesmo tempo: vale a primeira verificação
        var facts = new InactiveAccountDeletionFacts(
            UserExists: false, PremiumInForce: true, NoticeFromPreviousCycle: true,
            FinalNoticeSentAt: null, DeletionEligibleAt: null);

        // Act & Assert
        Assert.Equal(InactiveAccountDeletionEligibility.UserNotFound, InactiveAccountDeletionPolicy.Evaluate(facts, NowUtc).Eligibility);
        Assert.Equal(InactiveAccountDeletionEligibility.PremiumActive,
            InactiveAccountDeletionPolicy.Evaluate(facts with { UserExists = true }, NowUtc).Eligibility);
        Assert.Equal(InactiveAccountDeletionEligibility.ReturnedAfterNotice,
            InactiveAccountDeletionPolicy.Evaluate(facts with { UserExists = true, PremiumInForce = false }, NowUtc).Eligibility);
        Assert.Equal(InactiveAccountDeletionEligibility.FinalNoticeNotSent,
            InactiveAccountDeletionPolicy.Evaluate(
                facts with { UserExists = true, PremiumInForce = false, NoticeFromPreviousCycle = false }, NowUtc).Eligibility);
    }

    [Fact]
    public void BuildFacts_InCurrentCycle_ShouldKeepTheNoticeDates()
    {
        // Act
        var facts = InactiveAccountDeletionPolicy.BuildFacts(ActiveUser(), CycleAccessAt, FinalNotice(), null);

        // Assert
        Assert.Equal(new InactiveAccountDeletionFacts(true, false, false, FinalNoticeSentAt, DeletionEligibleAt), facts);
    }

    [Fact]
    public void BuildFacts_InPreviousCycle_ShouldDropDatesAndFlagTheNotice()
    {
        // Act
        var facts = InactiveAccountDeletionPolicy.BuildFacts(ActiveUser(), NowUtc.AddDays(-1), FinalNotice(), null);

        // Assert
        Assert.Equal(new InactiveAccountDeletionFacts(true, false, true, null, null), facts);
    }

    [Fact]
    public void BuildFacts_WithDeletedUserAndPremium_ShouldReflectBoth()
    {
        // Arrange
        var user = ActiveUser();
        user.IsDeleted = true;
        var subscription = new Subscription { Plan = PlanType.Premium, Status = SubscriptionStatus.Trial };

        // Act
        var facts = InactiveAccountDeletionPolicy.BuildFacts(user, CycleAccessAt, null, subscription);

        // Assert
        Assert.False(facts.UserExists);
        Assert.True(facts.PremiumInForce);
        Assert.False(facts.NoticeFromPreviousCycle);
    }

    // --- ResolveReference ---

    [Fact]
    public void ResolveReference_WithPresence_ShouldUseLastAccess()
    {
        // Arrange
        var presence = new UserPresence { LastAccessAt = NowUtc.AddDays(-10) };

        // Act
        var reference = InactiveAccountDeletionPolicy.ResolveReference(presence, FinalNotice(), NowUtc.AddDays(-300));

        // Assert
        Assert.Equal(NowUtc.AddDays(-10), reference);
    }

    [Fact]
    public void ResolveReference_WithoutPresence_ShouldUseCycleReference()
    {
        // Act
        var reference = InactiveAccountDeletionPolicy.ResolveReference(null, FinalNotice(), NowUtc.AddDays(-300));

        // Assert
        Assert.Equal(CycleAccessAt, reference);
    }

    [Fact]
    public void ResolveReference_WithoutPresenceAndNotice_ShouldUseFallback()
    {
        // Act
        var reference = InactiveAccountDeletionPolicy.ResolveReference(null, null, NowUtc.AddDays(-300));

        // Assert
        Assert.Equal(NowUtc.AddDays(-300), reference);
    }

    [Fact]
    public void ResolveReference_WithNothing_ShouldReturnNull()
    {
        // Act & Assert
        Assert.Null(InactiveAccountDeletionPolicy.ResolveReference(null, null, null));
    }

    private static User ActiveUser() => new() { Id = "507f1f77bcf86cd799439011" };

    private static UserInactivityNotice FinalNotice() => new()
    {
        CycleAccessAt = CycleAccessAt,
        ReminderSentAt = NowUtc.AddDays(-35),
        FinalNoticeSentAt = FinalNoticeSentAt,
        DeletionEligibleAt = DeletionEligibleAt,
    };
}
