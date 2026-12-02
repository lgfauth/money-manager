using System.Globalization;
using Microsoft.Extensions.Logging;
using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.DTOs.Response;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Interfaces;

namespace MoneyManager.Application.Services.Assistant;

public interface IAssistantMetricsService
{
    /// <summary>
    /// KPIs do período (já validado por <c>AssistantMetricsRequestValidator</c>) e do período anterior
    /// de mesmo tamanho, séries por dia ou semana, satisfação por versão do prompt, últimos 👎 com
    /// comentário e alertas de teto de custo e de taxa de erro do dia.
    /// </summary>
    Task<AssistantMetricsResponseDto> GetMetricsAsync(AssistantMetricsRequestDto request);

    /// <summary>Chamadas, erros, duração média e satisfação por ferramenta no período.</summary>
    Task<AssistantToolMetricsResponseDto> GetToolMetricsAsync(AssistantMetricsRequestDto request);
}

/// <summary>
/// Métricas do Dashboard do assistente no Backoffice (especificação 009). Lê as mensagens do
/// período sem conteúdo (<see cref="IAssistantMessageRepository.GetForMetricsAsync"/>) e agrega em
/// memória, com os dias contados no calendário de Brasília. Definições dos KPIs:
/// <list type="bullet">
/// <item>perguntas: mensagens do usuário; usuários ativos: autores distintos das perguntas;</item>
/// <item>satisfação: 👍 / (👍 + 👎) das respostas; taxa de avaliadas: respostas avaliadas / respostas;</item>
/// <item>taxa de erro: perguntas com status Error ou Timeout / perguntas;</item>
/// <item>latência: p50 e p95 (posição mais próxima) de <c>LatencyMs</c> das respostas;</item>
/// <item>custo: soma de <c>CostUsd</c> e média por pergunta; iterações: média por resposta.</item>
/// </list>
/// </summary>
public class AssistantMetricsService : IAssistantMetricsService
{
    public const int DefaultDays = 30;

    /// <summary>Limite de mensagens lidas por consulta; acima dele a resposta vem marcada como incompleta.</summary>
    public const int MaxMessagesPerQuery = 100_000;

    /// <summary>O alerta de taxa de erro só aparece com pelo menos este número de perguntas no dia.</summary>
    public const int MinQuestionsForErrorAlert = 5;

    public const int RecentNegativeFeedbackLimit = 10;

    public const string CostCapAlert = "cost_cap_reached";
    public const string ErrorRateAlert = "error_rate_high";

    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    private static readonly AssistantMessageStatus[] ErrorStatuses = [AssistantMessageStatus.Error, AssistantMessageStatus.Timeout];

    private readonly IUnitOfWork _unitOfWork;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<AssistantMetricsService> _logger;

    public AssistantMetricsService(IUnitOfWork unitOfWork, TimeProvider timeProvider, ILogger<AssistantMetricsService> logger)
    {
        _unitOfWork = unitOfWork;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<AssistantMetricsResponseDto> GetMetricsAsync(AssistantMetricsRequestDto request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var now = _timeProvider.GetUtcNow();
        var (from, to) = ResolvePeriod(request, now);
        var days = to.DayNumber - from.DayNumber + 1;
        var previousFrom = from.AddDays(-days);
        var previousTo = from.AddDays(-1);
        var granularity = request.Granularity ?? "day";

        // Uma leitura cobre o período anterior e o atual
        var messages = await _unitOfWork.AssistantMessages.GetForMetricsAsync(
            AssistantCalendar.StartOfDayUtc(previousFrom), AssistantCalendar.StartOfDayUtc(to.AddDays(1)), MaxMessagesPerQuery);
        var current = messages.Where(message => AssistantCalendar.DateOf(message.CreatedAt) >= from).ToList();
        var previous = messages.Where(message => AssistantCalendar.DateOf(message.CreatedAt) < from).ToList();
        var answers = current.Where(IsAnswer).ToList();

        var response = new AssistantMetricsResponseDto
        {
            Period = new AssistantMetricsPeriodDto { From = from, To = to },
            PreviousPeriod = new AssistantMetricsPeriodDto { From = previousFrom, To = previousTo },
            Granularity = granularity,
            Current = ComputeKpis(current),
            Previous = ComputeKpis(previous),
            Series = BuildSeries(current, from, to, granularity),
            ByPromptVersion = answers
                .GroupBy(message => message.PromptVersion)
                .OrderBy(group => group.Key ?? int.MinValue)
                .Select(group =>
                {
                    var (up, down) = CountRatings(group);
                    return new AssistantPromptSatisfactionDto
                    {
                        PromptVersion = group.Key,
                        Answers = group.Count(),
                        ThumbsUp = up,
                        ThumbsDown = down,
                        Satisfaction = Ratio(up, up + down)
                    };
                })
                .ToList(),
            RecentNegativeFeedback = answers
                .Where(message => message.Feedback is { Rating: AssistantFeedbackRating.Down } feedback && !string.IsNullOrWhiteSpace(feedback.Comment))
                .OrderByDescending(message => message.Feedback!.UpdatedAt)
                .Take(RecentNegativeFeedbackLimit)
                .Select(message => new AssistantNegativeFeedbackDto
                {
                    MessageId = message.Id,
                    ConversationId = message.ConversationId,
                    AnsweredAt = message.CreatedAt,
                    RatedAt = message.Feedback!.UpdatedAt,
                    Reason = message.Feedback.Reason,
                    Comment = message.Feedback.Comment!.Trim(),
                    PromptVersion = message.PromptVersion
                })
                .ToList(),
            IsTruncated = messages.Count >= MaxMessagesPerQuery
        };

        await FillStatusAndAlertsAsync(response, now);

        _logger.LogInformation(
            "Métricas do assistente: {Days} dias, {MessageCount} mensagens lidas, {AlertCount} alertas, incompleto {IsTruncated}",
            days, messages.Count, response.Alerts.Count, response.IsTruncated);

        return response;
    }

    public async Task<AssistantToolMetricsResponseDto> GetToolMetricsAsync(AssistantMetricsRequestDto request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var (from, to) = ResolvePeriod(request, _timeProvider.GetUtcNow());

        var messages = await _unitOfWork.AssistantMessages.GetForMetricsAsync(
            AssistantCalendar.StartOfDayUtc(from), AssistantCalendar.StartOfDayUtc(to.AddDays(1)), MaxMessagesPerQuery);
        var answers = messages.Where(IsAnswer).ToList();

        var tools = answers
            .SelectMany(message => message.ToolCalls.Select(call => (Message: message, Call: call)))
            .GroupBy(item => item.Call.Name, StringComparer.Ordinal)
            .Select(group =>
            {
                var calls = group.Count();
                var errors = group.Count(item => !item.Call.IsSuccess);
                var usedBy = group.Select(item => item.Message).DistinctBy(message => message.Id).ToList();
                var (up, down) = CountRatings(usedBy);
                return new AssistantToolMetricsDto
                {
                    ToolName = group.Key,
                    Calls = calls,
                    Errors = errors,
                    ErrorRate = Ratio(errors, calls),
                    AverageDurationMs = group.Average(item => (double)item.Call.DurationMs),
                    Answers = usedBy.Count,
                    ThumbsUp = up,
                    ThumbsDown = down,
                    Satisfaction = Ratio(up, up + down)
                };
            })
            .OrderByDescending(tool => tool.Calls)
            .ThenBy(tool => tool.ToolName, StringComparer.Ordinal)
            .ToList();

        return new AssistantToolMetricsResponseDto
        {
            Period = new AssistantMetricsPeriodDto { From = from, To = to },
            Tools = tools,
            IsTruncated = messages.Count >= MaxMessagesPerQuery
        };
    }

    /// <summary>KPIs de um conjunto de mensagens, conforme as definições do documento de origem.</summary>
    internal static AssistantKpisDto ComputeKpis(IReadOnlyCollection<AssistantMessage> messages)
    {
        var questions = messages.Where(message => message.Role == AssistantMessageRole.User).ToList();
        var answers = messages.Where(IsAnswer).ToList();
        var (up, down) = CountRatings(answers);
        var rated = answers.Count(message => message.Feedback is not null);
        var errors = questions.Count(message => ErrorStatuses.Contains(message.Status));
        var latencies = answers.Select(message => message.LatencyMs).Order().ToList();
        var totalCost = messages.Sum(message => message.CostUsd ?? 0m);

        return new AssistantKpisDto
        {
            Questions = questions.Count,
            ActiveUsers = questions.Select(message => message.UserId).Distinct(StringComparer.Ordinal).Count(),
            Answers = answers.Count,
            RatedAnswers = rated,
            ThumbsUp = up,
            ThumbsDown = down,
            Satisfaction = Ratio(up, up + down),
            RatedRate = Ratio(rated, answers.Count),
            Errors = errors,
            ErrorRate = Ratio(errors, questions.Count),
            LatencyP50Ms = Percentile(latencies, 0.50),
            LatencyP95Ms = Percentile(latencies, 0.95),
            TotalCostUsd = totalCost,
            AverageCostUsd = questions.Count == 0 ? null : Math.Round(totalCost / questions.Count, 6),
            AverageIterations = answers.Count == 0 ? null : answers.Average(message => message.Iterations)
        };
    }

    /// <summary>
    /// Percentil pela posição mais próxima: o menor valor com pelo menos <paramref name="percentile"/>
    /// dos valores até ele (p50 de 100, 200, 300 e 400 é 200; p95 é 400).
    /// </summary>
    internal static long? Percentile(IReadOnlyList<long> sorted, double percentile)
    {
        if (sorted.Count == 0)
            return null;

        var rank = (int)Math.Ceiling(percentile * sorted.Count);
        return sorted[Math.Clamp(rank - 1, 0, sorted.Count - 1)];
    }

    /// <summary>Um ponto por dia ou por semana (segunda a domingo), inclusive os sem mensagens.</summary>
    private static List<AssistantMetricsPointDto> BuildSeries(
        IReadOnlyCollection<AssistantMessage> messages, DateOnly from, DateOnly to, string granularity)
    {
        var weekly = granularity == "week";
        DateOnly BucketOf(DateOnly date)
        {
            if (!weekly)
                return date;

            var monday = date.AddDays(-(((int)date.DayOfWeek + 6) % 7));
            return monday < from ? from : monday;
        }

        var byBucket = messages
            .GroupBy(message => BucketOf(AssistantCalendar.DateOf(message.CreatedAt)))
            .ToDictionary(group => group.Key, group => group.ToList());

        var buckets = new List<DateOnly>();
        for (var day = from; day <= to; day = day.AddDays(1))
        {
            var bucket = BucketOf(day);
            if (buckets.Count == 0 || buckets[^1] != bucket)
                buckets.Add(bucket);
        }

        var points = new List<AssistantMetricsPointDto>(buckets.Count);
        foreach (var bucket in buckets)
        {
            var items = byBucket.GetValueOrDefault(bucket) ?? [];
            var kpis = ComputeKpis(items);
            points.Add(new AssistantMetricsPointDto
            {
                Date = bucket,
                Questions = kpis.Questions,
                ActiveUsers = kpis.ActiveUsers,
                Errors = kpis.Errors,
                ThumbsUp = kpis.ThumbsUp,
                ThumbsDown = kpis.ThumbsDown,
                Satisfaction = kpis.Satisfaction,
                CostUsd = kpis.TotalCostUsd
            });
        }

        return points;
    }

    /// <summary>Gasto do mês contra o teto e taxa de erro de hoje contra o limiar, no calendário de Brasília.</summary>
    private async Task FillStatusAndAlertsAsync(AssistantMetricsResponseDto response, DateTimeOffset now)
    {
        var settings = await _unitOfWork.AssistantSettings.GetAsync() ?? new AssistantSettings();
        var (monthStart, monthEnd) = AssistantCalendar.Month(now);
        var (dayStart, dayEnd) = AssistantCalendar.Day(now);

        var monthCost = await _unitOfWork.AssistantMessages.SumCostUsdAsync(monthStart, monthEnd);
        var today = ComputeKpis(await _unitOfWork.AssistantMessages.GetForMetricsAsync(dayStart, dayEnd, MaxMessagesPerQuery));

        response.Status = new AssistantMetricsStatusDto
        {
            MonthCostUsd = monthCost,
            MonthlyCostCapUsd = settings.MonthlyCostCapUsd,
            TodayQuestions = today.Questions,
            TodayErrors = today.Errors,
            ErrorAlertThresholdPercent = settings.ErrorAlertThresholdPercent
        };

        if (settings.MonthlyCostCapUsd > 0 && monthCost >= settings.MonthlyCostCapUsd)
        {
            response.Alerts.Add(new AssistantAlertDto
            {
                Code = CostCapAlert,
                Message = string.Create(PtBr, $"Teto de custo do mês atingido: US$ {monthCost:0.00##} de US$ {settings.MonthlyCostCapUsd:0.00##}. ") +
                          "O assistente recusa novas perguntas até o dia 1º do próximo mês."
            });
        }

        if (today.Questions >= MinQuestionsForErrorAlert && today.ErrorRate * 100 > settings.ErrorAlertThresholdPercent)
        {
            response.Alerts.Add(new AssistantAlertDto
            {
                Code = ErrorRateAlert,
                Message = string.Create(PtBr, $"Taxa de erro de hoje em {today.ErrorRate * 100:0}% ({today.Errors} de {today.Questions} perguntas), ") +
                          $"acima do limiar de {settings.ErrorAlertThresholdPercent}%."
            });
        }
    }

    /// <summary>Período pedido ou, sem datas, os últimos <see cref="DefaultDays"/> dias até hoje (Brasília).</summary>
    private static (DateOnly From, DateOnly To) ResolvePeriod(AssistantMetricsRequestDto request, DateTimeOffset now)
    {
        if (request.From is { } from && request.To is { } to)
            return (from, to);

        var today = AssistantCalendar.Today(now);
        return (today.AddDays(-(DefaultDays - 1)), today);
    }

    private static bool IsAnswer(AssistantMessage message) => message.Role == AssistantMessageRole.Assistant;

    private static (int Up, int Down) CountRatings(IEnumerable<AssistantMessage> answers)
    {
        var up = 0;
        var down = 0;
        foreach (var message in answers)
        {
            if (message.Feedback?.Rating == AssistantFeedbackRating.Up)
                up++;
            else if (message.Feedback?.Rating == AssistantFeedbackRating.Down)
                down++;
        }

        return (up, down);
    }

    private static double? Ratio(int part, int total) => total == 0 ? null : (double)part / total;
}
