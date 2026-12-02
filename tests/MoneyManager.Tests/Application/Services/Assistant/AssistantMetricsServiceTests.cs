using Microsoft.Extensions.Logging.Abstractions;
using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.Services.Assistant;
using MoneyManager.Application.Validators;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Interfaces;
using NSubstitute;
using Xunit;

namespace MoneyManager.Tests.Application.Services.Assistant;

public class AssistantMetricsServiceTests
{
    // 01/12/2026 12:00 em Brasília (UTC-3)
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 15, 0, 0, TimeSpan.Zero);

    // Período 25/11 a 30/11 (6 dias); anterior 19/11 a 24/11
    private static readonly DateOnly From = new(2026, 11, 25);
    private static readonly DateOnly To = new(2026, 11, 30);
    private static readonly DateTime ReadStartUtc = new(2026, 11, 19, 3, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime PeriodStartUtc = new(2026, 11, 25, 3, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime ReadEndUtc = new(2026, 12, 1, 3, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime TodayStartUtc = new(2026, 12, 1, 3, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime TodayEndUtc = new(2026, 12, 2, 3, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime MonthEndUtc = new(2027, 1, 1, 3, 0, 0, DateTimeKind.Utc);

    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly IAssistantMessageRepository _messages = Substitute.For<IAssistantMessageRepository>();
    private readonly IAssistantSettingsRepository _settings = Substitute.For<IAssistantSettingsRepository>();

    public AssistantMetricsServiceTests()
    {
        _unitOfWork.AssistantMessages.Returns(_messages);
        _unitOfWork.AssistantSettings.Returns(_settings);
        _settings.GetAsync().Returns(new AssistantSettings { MonthlyCostCapUsd = 10m, ErrorAlertThresholdPercent = 10 });
        _messages.GetForMetricsAsync(Arg.Any<DateTime>(), Arg.Any<DateTime>(), Arg.Any<int>()).Returns([]);
        _messages.GetForMetricsAsync(ReadStartUtc, ReadEndUtc, Arg.Any<int>()).Returns(KnownMessages());
        _messages.GetForMetricsAsync(PeriodStartUtc, ReadEndUtc, Arg.Any<int>())
            .Returns(KnownMessages().Where(message => message.CreatedAt >= PeriodStartUtc).ToList());
    }

    private AssistantMetricsService CreateService() =>
        new(_unitOfWork, new FixedTimeProvider(Now), NullLogger<AssistantMetricsService>.Instance);

    private static AssistantMetricsRequestDto Request(string? granularity = null) => new() { From = From, To = To, Granularity = granularity };

    private static AssistantMessage Question(string userId, DateTime createdAt, AssistantMessageStatus status = AssistantMessageStatus.Ok) => new()
    {
        UserId = userId,
        Role = AssistantMessageRole.User,
        Status = status,
        CreatedAt = createdAt
    };

    private static AssistantMessage Answer(
        string userId,
        DateTime createdAt,
        long latencyMs,
        decimal? costUsd,
        int iterations,
        int promptVersion,
        AssistantFeedback? feedback = null,
        AssistantMessageStatus status = AssistantMessageStatus.Ok,
        params AssistantToolCall[] tools) => new()
    {
        UserId = userId,
        ConversationId = $"conv-{userId}",
        Role = AssistantMessageRole.Assistant,
        Status = status,
        CreatedAt = createdAt,
        LatencyMs = latencyMs,
        CostUsd = costUsd,
        Iterations = iterations,
        PromptVersion = promptVersion,
        Feedback = feedback,
        ToolCalls = [.. tools]
    };

    private static AssistantFeedback Rating(AssistantFeedbackRating rating, string? comment = null, string? reason = null, int day = 28) => new()
    {
        Rating = rating,
        Comment = comment,
        Reason = reason,
        CreatedAt = new DateTime(2026, 11, day, 12, 0, 0, DateTimeKind.Utc),
        UpdatedAt = new DateTime(2026, 11, day, 12, 0, 0, DateTimeKind.Utc)
    };

    private static AssistantToolCall Tool(string name, bool success, long durationMs) => new() { Name = name, IsSuccess = success, DurationMs = durationMs };

    private static DateTime Utc(int day, int hour, int minute = 0) => new(2026, 11, day, hour, minute, 0, DateTimeKind.Utc);

    /// <summary>
    /// Período atual: 5 perguntas de 3 usuários (2 com erro), 4 respostas com latências 100, 200, 300 e
    /// 400 ms, custo 0,006, iterações 2, 1, 3 e 6, avaliações 👍 e dois 👎 (um com comentário).
    /// Período anterior: 1 pergunta às 23h30 de 24/11 em Brasília (02h30 UTC de 25/11).
    /// </summary>
    private static List<AssistantMessage> KnownMessages() =>
    [
        Question("u1", Utc(25, 2, 30)),
        Answer("u1", Utc(25, 2, 31), 1000, 0.010m, 1, 1, Rating(AssistantFeedbackRating.Up, day: 25)),

        Question("u3", Utc(25, 3, 0)),
        Question("u1", Utc(25, 12)),
        Answer("u1", Utc(25, 12, 1), 100, 0.001m, 2, 1, Rating(AssistantFeedbackRating.Up), tools: Tool("buscar_transacoes", true, 50)),
        Question("u1", Utc(26, 12)),
        Answer("u1", Utc(26, 12, 1), 200, 0.002m, 1, 1, Rating(AssistantFeedbackRating.Down, "  Errou o total  ", "wrong"),
            tools: [Tool("buscar_transacoes", false, 30), Tool("saldo_contas", true, 10)]),
        Question("u2", Utc(26, 15), AssistantMessageStatus.Error),
        Answer("u2", Utc(26, 15, 1), 300, 0.003m, 3, 2, status: AssistantMessageStatus.Error),
        Question("u2", Utc(30, 15), AssistantMessageStatus.Timeout),
        Answer("u2", Utc(30, 15, 1), 400, null, 6, 2, Rating(AssistantFeedbackRating.Down, day: 30), AssistantMessageStatus.Timeout)
    ];

    [Fact]
    public async Task GetMetricsAsync_ShouldComputeEveryKpiFromKnownMessages()
    {
        // Act
        var result = await CreateService().GetMetricsAsync(Request());
        var kpis = result.Current;

        // Assert
        Assert.Equal(5, kpis.Questions);
        Assert.Equal(3, kpis.ActiveUsers);
        Assert.Equal(4, kpis.Answers);
        Assert.Equal(3, kpis.RatedAnswers);
        Assert.Equal(1, kpis.ThumbsUp);
        Assert.Equal(2, kpis.ThumbsDown);
        Assert.Equal(1.0 / 3, kpis.Satisfaction!.Value, 6);
        Assert.Equal(0.75, kpis.RatedRate);
        Assert.Equal(2, kpis.Errors);
        Assert.Equal(0.4, kpis.ErrorRate);
        Assert.Equal(200, kpis.LatencyP50Ms);
        Assert.Equal(400, kpis.LatencyP95Ms);
        Assert.Equal(0.006m, kpis.TotalCostUsd);
        Assert.Equal(0.0012m, kpis.AverageCostUsd);
        Assert.Equal(3.0, kpis.AverageIterations);
    }

    [Fact]
    public async Task GetMetricsAsync_ShouldCompareWithThePreviousPeriodSplitAtMidnightInBrasilia()
    {
        // Act
        var result = await CreateService().GetMetricsAsync(Request());

        // Assert: 02h30 UTC de 25/11 ainda é 24/11 em Brasília
        Assert.Equal(new DateOnly(2026, 11, 19), result.PreviousPeriod.From);
        Assert.Equal(new DateOnly(2026, 11, 24), result.PreviousPeriod.To);
        Assert.Equal(1, result.Previous.Questions);
        Assert.Equal(1, result.Previous.ActiveUsers);
        Assert.Equal(1.0, result.Previous.Satisfaction);
        Assert.Equal(1000, result.Previous.LatencyP50Ms);
        Assert.Equal(0.010m, result.Previous.TotalCostUsd);
    }

    [Fact]
    public async Task GetMetricsAsync_ShouldBuildOneDailyPointPerDayIncludingEmptyDays()
    {
        // Act
        var result = await CreateService().GetMetricsAsync(Request());

        // Assert
        Assert.Equal(6, result.Series.Count);
        Assert.Equal(From, result.Series[0].Date);
        Assert.Equal(To, result.Series[^1].Date);

        var first = result.Series[0];
        Assert.Equal(2, first.Questions);
        Assert.Equal(2, first.ActiveUsers);
        Assert.Equal(1.0, first.Satisfaction);
        Assert.Equal(0.001m, first.CostUsd);

        var second = result.Series[1];
        Assert.Equal(1, second.Errors);
        Assert.Equal(0.005m, second.CostUsd);
        Assert.Equal(0.0, second.Satisfaction);

        Assert.All(result.Series.Skip(2).Take(3), point =>
        {
            Assert.Equal(0, point.Questions);
            Assert.Null(point.Satisfaction);
            Assert.Equal(0m, point.CostUsd);
        });
    }

    [Fact]
    public async Task GetMetricsAsync_WithWeeklyGranularity_ShouldStartWeeksOnMonday()
    {
        // Act: 25/11 é quarta-feira e 30/11 é segunda-feira
        var result = await CreateService().GetMetricsAsync(Request("week"));

        // Assert
        Assert.Equal("week", result.Granularity);
        Assert.Equal([From, To], result.Series.Select(point => point.Date));
        Assert.Equal(4, result.Series[0].Questions);
        Assert.Equal(1, result.Series[1].Questions);
    }

    [Fact]
    public async Task GetMetricsAsync_ShouldGroupSatisfactionByPromptVersionAndListCommentedThumbsDown()
    {
        // Act
        var result = await CreateService().GetMetricsAsync(Request());

        // Assert
        Assert.Collection(result.ByPromptVersion,
            v1 =>
            {
                Assert.Equal(1, v1.PromptVersion);
                Assert.Equal(2, v1.Answers);
                Assert.Equal(0.5, v1.Satisfaction);
            },
            v2 =>
            {
                Assert.Equal(2, v2.PromptVersion);
                Assert.Equal(2, v2.Answers);
                Assert.Equal(0.0, v2.Satisfaction);
            });

        var negative = Assert.Single(result.RecentNegativeFeedback);
        Assert.Equal("Errou o total", negative.Comment);
        Assert.Equal("wrong", negative.Reason);
        Assert.Equal(1, negative.PromptVersion);
        Assert.Equal("conv-u1", negative.ConversationId);
    }

    [Fact]
    public async Task GetMetricsAsync_WithoutMessages_ShouldReturnZerosAndEmptySeries()
    {
        // Arrange
        _messages.GetForMetricsAsync(ReadStartUtc, ReadEndUtc, Arg.Any<int>()).Returns([]);

        // Act
        var result = await CreateService().GetMetricsAsync(Request());

        // Assert
        Assert.Equal(0, result.Current.Questions);
        Assert.Null(result.Current.Satisfaction);
        Assert.Null(result.Current.ErrorRate);
        Assert.Null(result.Current.LatencyP50Ms);
        Assert.Null(result.Current.AverageCostUsd);
        Assert.Equal(0m, result.Current.TotalCostUsd);
        Assert.Equal(6, result.Series.Count);
        Assert.All(result.Series, point => Assert.Equal(0, point.Questions));
        Assert.Empty(result.ByPromptVersion);
        Assert.Empty(result.RecentNegativeFeedback);
        Assert.Empty(result.Alerts);
        Assert.False(result.IsTruncated);
    }

    [Fact]
    public async Task GetMetricsAsync_WithoutDates_ShouldUseTheLast30DaysUntilTodayInBrasilia()
    {
        // Act
        var result = await CreateService().GetMetricsAsync(new AssistantMetricsRequestDto());

        // Assert: hoje é 01/12; o período anterior começa 30 dias antes de 02/11
        Assert.Equal(new DateOnly(2026, 11, 2), result.Period.From);
        Assert.Equal(new DateOnly(2026, 12, 1), result.Period.To);
        await _messages.Received().GetForMetricsAsync(
            new DateTime(2026, 10, 3, 3, 0, 0, DateTimeKind.Utc), new DateTime(2026, 12, 2, 3, 0, 0, DateTimeKind.Utc), Arg.Any<int>());
    }

    [Fact]
    public async Task GetMetricsAsync_WhenMonthCostReachesTheCap_ShouldAlert()
    {
        // Arrange
        _messages.SumCostUsdAsync(TodayStartUtc, MonthEndUtc).Returns(10m);

        // Act
        var result = await CreateService().GetMetricsAsync(Request());

        // Assert
        var alert = Assert.Single(result.Alerts);
        Assert.Equal(AssistantMetricsService.CostCapAlert, alert.Code);
        Assert.Contains("US$ 10,00 de US$ 10,00", alert.Message);
        Assert.Equal(10m, result.Status.MonthCostUsd);
    }

    [Fact]
    public async Task GetMetricsAsync_WhenTodayErrorRateIsAboveTheThresholdWithFiveQuestions_ShouldAlert()
    {
        // Arrange: 1 erro em 5 perguntas hoje = 20%, acima de 10%
        var today = new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);
        _messages.GetForMetricsAsync(TodayStartUtc, TodayEndUtc, Arg.Any<int>()).Returns(
        [
            Question("a", today, AssistantMessageStatus.Error),
            Question("b", today), Question("c", today), Question("d", today), Question("e", today)
        ]);

        // Act
        var result = await CreateService().GetMetricsAsync(Request());

        // Assert
        var alert = Assert.Single(result.Alerts);
        Assert.Equal(AssistantMetricsService.ErrorRateAlert, alert.Code);
        Assert.Contains("20%", alert.Message);
        Assert.Equal(5, result.Status.TodayQuestions);
        Assert.Equal(1, result.Status.TodayErrors);
    }

    [Fact]
    public async Task GetMetricsAsync_WithFewerThanFiveQuestionsToday_ShouldNotAlertEvenWithAllErrors()
    {
        // Arrange
        var today = new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);
        _messages.GetForMetricsAsync(TodayStartUtc, TodayEndUtc, Arg.Any<int>()).Returns(
            Enumerable.Range(0, 4).Select(index => Question($"u{index}", today, AssistantMessageStatus.Error)).ToList());

        // Act
        var result = await CreateService().GetMetricsAsync(Request());

        // Assert
        Assert.Empty(result.Alerts);
        Assert.Equal(4, result.Status.TodayErrors);
    }

    [Fact]
    public async Task GetToolMetricsAsync_ShouldSummarizeCallsErrorsDurationAndSatisfactionPerTool()
    {
        // Act
        var result = await CreateService().GetToolMetricsAsync(Request());

        // Assert
        Assert.Collection(result.Tools,
            search =>
            {
                Assert.Equal("buscar_transacoes", search.ToolName);
                Assert.Equal(2, search.Calls);
                Assert.Equal(1, search.Errors);
                Assert.Equal(0.5, search.ErrorRate);
                Assert.Equal(40.0, search.AverageDurationMs);
                Assert.Equal(2, search.Answers);
                Assert.Equal(0.5, search.Satisfaction);
            },
            balances =>
            {
                Assert.Equal("saldo_contas", balances.ToolName);
                Assert.Equal(1, balances.Calls);
                Assert.Equal(0.0, balances.ErrorRate);
                Assert.Equal(0.0, balances.Satisfaction);
            });
    }

    [Theory]
    [InlineData(new long[0], 0.95, null)]
    [InlineData(new long[] { 5 }, 0.95, 5L)]
    [InlineData(new long[] { 100, 200, 300, 400 }, 0.50, 200L)]
    [InlineData(new long[] { 100, 200, 300, 400 }, 0.95, 400L)]
    [InlineData(new long[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20 }, 0.95, 19L)]
    public void Percentile_ShouldUseTheNearestRank(long[] sorted, double percentile, long? expected)
    {
        // Act & Assert
        Assert.Equal(expected, AssistantMetricsService.Percentile(sorted, percentile));
    }

    [Theory]
    [InlineData("2026-11-01", "2026-11-30", null, true)]
    [InlineData(null, null, "week", true)]
    [InlineData("2026-01-01", "2026-12-31", null, true)]
    [InlineData("2026-01-01", "2027-01-02", null, false)]
    [InlineData("2026-11-30", "2026-11-01", null, false)]
    [InlineData("2026-11-01", null, null, false)]
    [InlineData("2026-11-01", "2026-11-30", "month", false)]
    public void Validator_ShouldAcceptOnlyConsistentPeriods(string? from, string? to, string? granularity, bool valid)
    {
        // Arrange
        var request = new AssistantMetricsRequestDto
        {
            From = from is null ? null : DateOnly.Parse(from),
            To = to is null ? null : DateOnly.Parse(to),
            Granularity = granularity
        };

        // Act
        var result = new AssistantMetricsRequestValidator().Validate(request);

        // Assert
        Assert.Equal(valid, result.IsValid);
    }
}
