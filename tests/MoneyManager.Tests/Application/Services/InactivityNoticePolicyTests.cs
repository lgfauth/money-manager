using MoneyManager.Application.Services;
using MoneyManager.Domain.Entities;
using Xunit;

namespace MoneyManager.Tests.Application.Services;

public class InactivityNoticePolicyTests
{
    private static readonly DateTime Now = new(2026, 12, 7, 13, 0, 0, DateTimeKind.Utc);
    private static readonly InactivityNoticeSettings Settings = new();

    private static DateTime DaysAgo(double days) => Now.AddDays(-days);

    private static InactivityNoticeKind Decide(DateTime reference, UserInactivityNotice? notice = null, bool remindersDisabled = false)
        => InactivityNoticePolicy.Decide(reference, notice, remindersDisabled, Settings, Now);

    // --- Marcos de 45 e 60 dias ---

    [Fact]
    public void Decide_With44DaysWithoutAccess_ShouldReturnNone()
    {
        Assert.Equal(InactivityNoticeKind.None, Decide(DaysAgo(44)));
    }

    [Fact]
    public void Decide_JustBefore45Days_ShouldReturnNone()
    {
        Assert.Equal(InactivityNoticeKind.None, Decide(DaysAgo(45).AddSeconds(1)));
    }

    [Fact]
    public void Decide_With45DaysWithoutAccess_ShouldReturnReminder()
    {
        Assert.Equal(InactivityNoticeKind.Reminder, Decide(DaysAgo(45)));
    }

    [Fact]
    public void Decide_With59DaysAndReminderSent_ShouldReturnNone()
    {
        // Arrange — lembrete enviado aos 45 dias, há 14 dias
        var reference = DaysAgo(59);
        var notice = Notice(reference, reminderSentAt: DaysAgo(14));

        // Act + Assert
        Assert.Equal(InactivityNoticeKind.None, Decide(reference, notice));
    }

    [Fact]
    public void Decide_With60DaysAndReminderSentSevenDaysAgo_ShouldReturnFinalNotice()
    {
        var reference = DaysAgo(60);
        Assert.Equal(InactivityNoticeKind.FinalNotice, Decide(reference, Notice(reference, reminderSentAt: DaysAgo(7))));
    }

    [Fact]
    public void Decide_With60DaysAndReminderSentLessThanSevenDaysAgo_ShouldWait()
    {
        // Arrange — quem atingiu os dois marcos de uma vez recebeu o lembrete há 6 dias
        var reference = DaysAgo(90);
        var notice = Notice(reference, reminderSentAt: DaysAgo(6.9));

        // Act + Assert — nem aviso final (intervalo) nem outro lembrete
        Assert.Equal(InactivityNoticeKind.None, Decide(reference, notice));
    }

    [Fact]
    public void Decide_With60DaysWithoutReminderAndRemindersEnabled_ShouldSendReminderFirst()
    {
        // Pessoa já com mais de 60 dias quando o job entra: primeiro o lembrete, o aviso final 7 dias depois
        Assert.Equal(InactivityNoticeKind.Reminder, Decide(DaysAgo(75)));
    }

    [Fact]
    public void Decide_With60DaysWithoutReminderAndRemindersDisabled_ShouldReturnFinalNoticeDirectly()
    {
        Assert.Equal(InactivityNoticeKind.FinalNotice, Decide(DaysAgo(60), remindersDisabled: true));
    }

    [Fact]
    public void Decide_With59DaysAndRemindersDisabled_ShouldReturnNone()
    {
        Assert.Equal(InactivityNoticeKind.None, Decide(DaysAgo(59), remindersDisabled: true));
    }

    [Fact]
    public void Decide_With45DaysAndRemindersDisabled_ShouldNotSendReminder()
    {
        Assert.Equal(InactivityNoticeKind.None, Decide(DaysAgo(45), remindersDisabled: true));
    }

    [Fact]
    public void Decide_WithReminderAndFinalNoticeSentInCycle_ShouldReturnNone()
    {
        var reference = DaysAgo(120);
        var notice = Notice(reference, reminderSentAt: DaysAgo(75), finalNoticeSentAt: DaysAgo(60));

        Assert.Equal(InactivityNoticeKind.None, Decide(reference, notice));
    }

    [Fact]
    public void Decide_WithFinalNoticeSentWithoutReminder_ShouldNotSendReminderAfterwards()
    {
        // Arrange — aviso final direto (lembretes desativados) e lembretes reativados depois
        var reference = DaysAgo(70);
        var notice = Notice(reference, finalNoticeSentAt: DaysAgo(10));

        // Act + Assert
        Assert.Equal(InactivityNoticeKind.None, Decide(reference, notice));
    }

    // --- Ciclo ---

    [Fact]
    public void Decide_WithReferenceAfterRecordedCycle_ShouldStartNewCycle()
    {
        // Arrange — voltou a acessar depois do aviso final e está há 46 dias sem acesso de novo
        var notice = Notice(DaysAgo(200), reminderSentAt: DaysAgo(155), finalNoticeSentAt: DaysAgo(140));

        // Act + Assert — as datas do ciclo anterior não valem
        Assert.Equal(InactivityNoticeKind.Reminder, Decide(DaysAgo(46), notice));
    }

    [Fact]
    public void Decide_NewCycleBefore45Days_ShouldReturnNone()
    {
        var notice = Notice(DaysAgo(200), reminderSentAt: DaysAgo(155), finalNoticeSentAt: DaysAgo(140));

        Assert.Equal(InactivityNoticeKind.None, Decide(DaysAgo(30), notice));
    }

    [Fact]
    public void Decide_NewCycleWithReminderFromOldCycle_ShouldNotUseOldReminderForFinalNotice()
    {
        // Arrange — lembrete do ciclo anterior é antigo, mas não conta no ciclo novo
        var notice = Notice(DaysAgo(300), reminderSentAt: DaysAgo(250));

        // Act + Assert — 65 dias no ciclo novo com lembretes ativos: lembrete primeiro
        Assert.Equal(InactivityNoticeKind.Reminder, Decide(DaysAgo(65), notice));
    }

    [Fact]
    public void Decide_WithSameReferenceAsCycle_ShouldKeepCycle()
    {
        var reference = DaysAgo(50);
        Assert.Equal(InactivityNoticeKind.None, Decide(reference, Notice(reference, reminderSentAt: DaysAgo(5))));
    }

    // --- Limites da consulta e datas ---

    [Fact]
    public void BuildQuery_ShouldUseTheSameLimitsAsDecide()
    {
        // Act
        var query = InactivityNoticePolicy.BuildQuery(Settings, Now, DaysAgo(400));

        // Assert
        Assert.Equal(DaysAgo(45), query.ReminderReferenceAtOrBeforeUtc);
        Assert.Equal(DaysAgo(60), query.FinalNoticeReferenceAtOrBeforeUtc);
        Assert.Equal(DaysAgo(7), query.ReminderSentAtOrBeforeUtc);
        Assert.Equal(DaysAgo(400), query.FallbackReferenceUtc);
        Assert.Equal(50, query.Limit);
    }

    [Fact]
    public void BuildQuery_WithCustomSettings_ShouldFollowThem()
    {
        // Arrange
        var settings = new InactivityNoticeSettings { ReminderDays = 30, FinalNoticeDays = 40, MinDaysBetweenNotices = 3, MaxEmailsPerRun = 10 };

        // Act
        var query = InactivityNoticePolicy.BuildQuery(settings, Now, null);

        // Assert
        Assert.Equal(DaysAgo(30), query.ReminderReferenceAtOrBeforeUtc);
        Assert.Equal(DaysAgo(40), query.FinalNoticeReferenceAtOrBeforeUtc);
        Assert.Equal(DaysAgo(3), query.ReminderSentAtOrBeforeUtc);
        Assert.Null(query.FallbackReferenceUtc);
        Assert.Equal(10, query.Limit);
    }

    [Fact]
    public void GetDeletionEligibleAt_ShouldAddGraceDaysToNoticeDate()
    {
        Assert.Equal(Now.AddDays(15), InactivityNoticePolicy.GetDeletionEligibleAt(Settings, Now));
        Assert.Equal(Now.AddDays(30), InactivityNoticePolicy.GetDeletionEligibleAt(new InactivityNoticeSettings { DeletionGraceDays = 30 }, Now));
    }

    [Theory]
    [InlineData(45, 45)]
    [InlineData(45.9, 45)]
    [InlineData(0, 0)]
    [InlineData(-1, 0)]
    public void GetDaysWithoutAccess_ShouldCountWholeDays(double daysAgo, int expected)
    {
        Assert.Equal(expected, InactivityNoticePolicy.GetDaysWithoutAccess(DaysAgo(daysAgo), Now));
    }

    // --- Configurações ---

    [Fact]
    public void Settings_Defaults_ShouldMatchDefinitionAndBeValid()
    {
        // Assert
        Assert.Equal(45, Settings.ReminderDays);
        Assert.Equal(60, Settings.FinalNoticeDays);
        Assert.Equal(7, Settings.MinDaysBetweenNotices);
        Assert.Equal(15, Settings.DeletionGraceDays);
        Assert.Equal(50, Settings.MaxEmailsPerRun);
        Assert.Empty(Settings.GetValidationErrors());
    }

    [Theory]
    [InlineData(0, 60, 7, 15, 50, "ReminderDays")]
    [InlineData(45, 45, 7, 15, 50, "FinalNoticeDays")]
    [InlineData(45, 60, -1, 15, 50, "MinDaysBetweenNotices")]
    [InlineData(45, 60, 7, 0, 50, "DeletionGraceDays")]
    [InlineData(45, 60, 7, 15, 0, "MaxEmailsPerRun")]
    [InlineData(45, 60, 7, 15, 1001, "MaxEmailsPerRun")]
    public void Settings_OutOfRange_ShouldReportTheField(
        int reminderDays, int finalNoticeDays, int minDaysBetween, int graceDays, int maxEmails, string field)
    {
        // Arrange
        var settings = new InactivityNoticeSettings
        {
            ReminderDays = reminderDays,
            FinalNoticeDays = finalNoticeDays,
            MinDaysBetweenNotices = minDaysBetween,
            DeletionGraceDays = graceDays,
            MaxEmailsPerRun = maxEmails,
        };

        // Act
        var errors = settings.GetValidationErrors();

        // Assert
        Assert.Single(errors);
        Assert.StartsWith(field, errors[0]);
    }

    private static UserInactivityNotice Notice(DateTime cycleAccessAt, DateTime? reminderSentAt = null, DateTime? finalNoticeSentAt = null)
        => new()
        {
            UserId = "6650a1b2c3d4e5f6a7b8c9d0",
            CycleAccessAt = cycleAccessAt,
            ReminderSentAt = reminderSentAt,
            FinalNoticeSentAt = finalNoticeSentAt,
            DeletionEligibleAt = finalNoticeSentAt?.AddDays(15),
        };
}
