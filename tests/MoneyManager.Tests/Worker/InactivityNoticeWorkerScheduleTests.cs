using TransactionSchedulerWorker.WorkerHost.Services;
using Xunit;

namespace MoneyManager.Tests.Worker;

public class InactivityNoticeWorkerScheduleTests
{
    private static readonly TimeZoneInfo Brasilia = TimeZoneInfo.FindSystemTimeZoneById("E. South America Standard Time");

    [Fact]
    public void GetLastDueRunUtc_BeforeTheHour_IsYesterdaysRun()
    {
        // Arrange — 09:59 de Brasília (12:59 UTC)
        var now = new DateTimeOffset(2026, 12, 7, 12, 59, 0, TimeSpan.Zero);

        // Act
        var due = InactivityNoticeWorker.GetLastDueRunUtc(now, Brasilia, 10, 0);

        // Assert — 10:00 de ontem em Brasília = 13:00 UTC
        Assert.Equal(new DateTimeOffset(2026, 12, 6, 13, 0, 0, TimeSpan.Zero), due);
    }

    [Fact]
    public void GetLastDueRunUtc_AtTheHour_IsTodaysRun()
    {
        // Arrange — 10:00 de Brasília
        var now = new DateTimeOffset(2026, 12, 7, 13, 0, 0, TimeSpan.Zero);

        // Act
        var due = InactivityNoticeWorker.GetLastDueRunUtc(now, Brasilia, 10, 0);

        // Assert
        Assert.Equal(now, due);
        Assert.Equal(TimeSpan.Zero, due.Offset);
    }

    [Fact]
    public void GetLastDueRunUtc_SameDayAfterTheRun_DoesNotChange_SoTheJobDoesNotRunAgain()
    {
        // Arrange — 10:01 e 23:59 de Brasília (23:59 já é o dia seguinte em UTC)
        var afterRun = new DateTimeOffset(2026, 12, 7, 13, 1, 0, TimeSpan.Zero);
        var endOfDay = new DateTimeOffset(2026, 12, 8, 2, 59, 0, TimeSpan.Zero);

        // Act
        var first = InactivityNoticeWorker.GetLastDueRunUtc(afterRun, Brasilia, 10, 0);
        var second = InactivityNoticeWorker.GetLastDueRunUtc(endOfDay, Brasilia, 10, 0);

        // Assert
        Assert.Equal(first, second);
    }

    [Fact]
    public void GetLastDueRunUtc_NextDayAtTheHour_Changes()
    {
        // Arrange
        var today = new DateTimeOffset(2026, 12, 7, 13, 30, 0, TimeSpan.Zero);
        var tomorrow = new DateTimeOffset(2026, 12, 8, 13, 0, 0, TimeSpan.Zero);

        // Act
        var first = InactivityNoticeWorker.GetLastDueRunUtc(today, Brasilia, 10, 0);
        var second = InactivityNoticeWorker.GetLastDueRunUtc(tomorrow, Brasilia, 10, 0);

        // Assert
        Assert.Equal(TimeSpan.FromDays(1), second - first);
    }

    [Fact]
    public void GetLastDueRunUtc_UsesTheConfiguredHourAndMinute()
    {
        // Arrange — 14:30 de Brasília, job ajustado para 14:15
        var now = new DateTimeOffset(2026, 12, 7, 17, 30, 0, TimeSpan.Zero);

        // Act
        var due = InactivityNoticeWorker.GetLastDueRunUtc(now, Brasilia, 14, 15);

        // Assert
        Assert.Equal(new DateTimeOffset(2026, 12, 7, 17, 15, 0, TimeSpan.Zero), due);
    }

    private const string Tz = "E. South America Standard Time";
    private static readonly DateTimeOffset TodayRun = new(2026, 12, 7, 13, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Tracker_FirstCheck_IsBaselineAndDoesNotRun()
    {
        // Arrange — o worker subiu depois das 10h: o horário de hoje já venceu
        var tracker = new InactivityNoticeWorker.DailyRunTracker();

        // Act / Assert
        Assert.False(tracker.ShouldRun(TodayRun, Tz, 10, 0));
    }

    [Fact]
    public void Tracker_SameDueRun_RunsOnlyOnce()
    {
        // Arrange — subiu antes das 10h (referência = 10h de ontem)
        var tracker = new InactivityNoticeWorker.DailyRunTracker();
        tracker.ShouldRun(TodayRun.AddDays(-1), Tz, 10, 0);

        // Act
        var atTen = tracker.ShouldRun(TodayRun, Tz, 10, 0);
        var laterSameDay = tracker.ShouldRun(TodayRun, Tz, 10, 0);
        var nextDay = tracker.ShouldRun(TodayRun.AddDays(1), Tz, 10, 0);

        // Assert
        Assert.True(atTen);
        Assert.False(laterSameDay);
        Assert.True(nextDay);
    }

    [Fact]
    public void Tracker_ScheduleChanged_DoesNotRunImmediately_ButRunsAtTheNewTime()
    {
        // Arrange — rodou às 10h; às 22h o Backoffice muda para 23:59
        var tracker = new InactivityNoticeWorker.DailyRunTracker();
        tracker.ShouldRun(TodayRun.AddDays(-1), Tz, 10, 0);
        tracker.ShouldRun(TodayRun, Tz, 10, 0);
        var yesterdayAt2359 = new DateTimeOffset(2026, 12, 7, 2, 59, 0, TimeSpan.Zero);
        var todayAt2359 = yesterdayAt2359.AddDays(1);

        // Act
        var onChange = tracker.ShouldRun(yesterdayAt2359, Tz, 23, 59);
        var beforeNewTime = tracker.ShouldRun(yesterdayAt2359, Tz, 23, 59);
        var atNewTime = tracker.ShouldRun(todayAt2359, Tz, 23, 59);

        // Assert
        Assert.False(onChange);
        Assert.False(beforeNewTime);
        Assert.True(atNewTime);
    }

    [Fact]
    public void Tracker_TimeZoneChanged_IsNewBaseline()
    {
        // Arrange
        var tracker = new InactivityNoticeWorker.DailyRunTracker();
        tracker.ShouldRun(TodayRun.AddDays(-1), Tz, 10, 0);

        // Act — mesmo horário, outro fuso: o horário vencido muda, mas não roda na troca
        var changed = tracker.ShouldRun(TodayRun.AddHours(3), "UTC", 10, 0);

        // Assert
        Assert.False(changed);
    }
}
