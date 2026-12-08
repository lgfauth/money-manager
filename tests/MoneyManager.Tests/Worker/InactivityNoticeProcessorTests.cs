using Microsoft.Extensions.Options;
using MoneyManager.Application.Services;
using MoneyManager.Observability;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using TransactionSchedulerWorker.WorkerHost.Options;
using TransactionSchedulerWorker.WorkerHost.Services;
using Xunit;

namespace MoneyManager.Tests.Worker;

public class InactivityNoticeProcessorTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 7, 13, 0, 0, TimeSpan.Zero);

    private readonly IProcessLogger _processLogger = Substitute.For<IProcessLogger>();
    private readonly IInactivityNoticeService _service = Substitute.For<IInactivityNoticeService>();
    private readonly ITimeProvider _timeProvider = Substitute.For<ITimeProvider>();

    public InactivityNoticeProcessorTests()
    {
        _timeProvider.GetUtcNow().Returns(Now);
    }

    private InactivityNoticeProcessor CreateProcessor(InactivityNoticeScheduleOptions? options = null)
        => new(_processLogger, _service, Options.Create(options ?? new InactivityNoticeScheduleOptions()), _timeProvider);

    [Fact]
    public async Task ProcessAsync_CallsServiceWithConfiguredRulesAndCurrentTime()
    {
        // Arrange
        InactivityNoticeSettings? received = null;
        _service.ProcessAsync(Arg.Do<InactivityNoticeSettings>(s => received = s), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(new InactivityNoticeRunResult(0, 0, 0, 0));
        var processor = CreateProcessor(new InactivityNoticeScheduleOptions
        {
            ReminderDays = 30,
            FinalNoticeDays = 50,
            MinDaysBetweenNotices = 5,
            DeletionGraceDays = 10,
            MaxEmailsPerRun = 20,
        });

        // Act
        await processor.ProcessAsync(CancellationToken.None);

        // Assert
        await _service.Received(1).ProcessAsync(
            Arg.Any<InactivityNoticeSettings>(),
            Arg.Is<DateTime>(d => d == Now.UtcDateTime && d.Kind == DateTimeKind.Utc),
            Arg.Any<CancellationToken>());
        Assert.NotNull(received);
        Assert.Equal(30, received!.ReminderDays);
        Assert.Equal(50, received.FinalNoticeDays);
        Assert.Equal(5, received.MinDaysBetweenNotices);
        Assert.Equal(10, received.DeletionGraceDays);
        Assert.Equal(20, received.MaxEmailsPerRun);
    }

    [Fact]
    public async Task ProcessAsync_RecordsCountsInTheProcessLog()
    {
        // Arrange
        _service.ProcessAsync(Arg.Any<InactivityNoticeSettings>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(new InactivityNoticeRunResult(RemindersQueued: 30, FinalNoticesQueued: 20, PendingForNextRun: 12, Failures: 0));
        var processor = CreateProcessor();

        // Act
        var result = await processor.ProcessAsync(CancellationToken.None);

        // Assert
        Assert.Equal(30, result.RemindersQueued);
        _processLogger.Received(1).AddStep(
            "Avisos de ausência finalizados",
            Arg.Is<Dictionary<string, object?>>(d =>
                Equals(d["remindersQueued"], 30)
                && Equals(d["finalNoticesQueued"], 20)
                && Equals(d["pendingForNextRun"], 12L)
                && Equals(d["failures"], 0)));
        _processLogger.DidNotReceive().AddWarning(Arg.Any<string>(), Arg.Any<Dictionary<string, object?>?>());
    }

    [Fact]
    public async Task ProcessAsync_RecordsOnlyRulesAndCounts_NeverPersonalData()
    {
        // Arrange
        var recorded = new List<Dictionary<string, object?>>();
        _processLogger.AddStep(Arg.Any<string>(), Arg.Do<Dictionary<string, object?>?>(d => { if (d is not null) recorded.Add(d); }));
        _service.ProcessAsync(Arg.Any<InactivityNoticeSettings>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(new InactivityNoticeRunResult(1, 1, 0, 0));
        var processor = CreateProcessor();

        // Act
        await processor.ProcessAsync(CancellationToken.None);

        // Assert — só regras, instante e contagens
        var allowed = new HashSet<string>
        {
            "nowUtc", "reminderDays", "finalNoticeDays", "minDaysBetweenNotices", "deletionGraceDays",
            "maxEmailsPerRun", "remindersQueued", "finalNoticesQueued", "pendingForNextRun", "failures",
        };
        Assert.Equal(2, recorded.Count);
        Assert.All(recorded.SelectMany(d => d.Keys), key => Assert.Contains(key, allowed));
    }

    [Fact]
    public async Task ProcessAsync_WithFailures_AddsWarning()
    {
        // Arrange
        _service.ProcessAsync(Arg.Any<InactivityNoticeSettings>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(new InactivityNoticeRunResult(2, 0, 0, Failures: 3));
        var processor = CreateProcessor();

        // Act
        await processor.ProcessAsync(CancellationToken.None);

        // Assert
        _processLogger.Received(1).AddWarning(
            "Avisos de ausência que não entraram na fila",
            Arg.Is<Dictionary<string, object?>?>(d => d != null && Equals(d["failures"], 3)));
    }

    [Fact]
    public async Task ProcessAsync_ServiceFails_PropagatesSoTheRunIsMarkedFailed()
    {
        // Arrange
        _service.ProcessAsync(Arg.Any<InactivityNoticeSettings>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("MongoDB indisponível"));
        var processor = CreateProcessor();

        // Act / Assert
        await Assert.ThrowsAsync<InvalidOperationException>(() => processor.ProcessAsync(CancellationToken.None));
        _processLogger.DidNotReceive().AddStep("Avisos de ausência finalizados", Arg.Any<Dictionary<string, object?>?>());
    }

    [Fact]
    public async Task ProcessAsync_PassesCancellationToken()
    {
        // Arrange
        using var cts = new CancellationTokenSource();
        _service.ProcessAsync(Arg.Any<InactivityNoticeSettings>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(new InactivityNoticeRunResult(0, 0, 0, 0));
        var processor = CreateProcessor();

        // Act
        await processor.ProcessAsync(cts.Token);

        // Assert
        await _service.Received(1).ProcessAsync(Arg.Any<InactivityNoticeSettings>(), Arg.Any<DateTime>(), cts.Token);
    }
}
