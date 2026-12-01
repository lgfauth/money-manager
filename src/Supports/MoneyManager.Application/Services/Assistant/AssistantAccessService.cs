using System.Globalization;
using Microsoft.Extensions.Logging;
using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.DTOs.Response;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Exceptions;
using MoneyManager.Domain.Interfaces;

namespace MoneyManager.Application.Services.Assistant;

public interface IAssistantAccessService
{
    /// <summary>
    /// Cota do dia, disponibilidade (ligado e teto de custo) e consentimento do usuário. Exige premium
    /// ativo (<see cref="PremiumRequiredException"/>).
    /// </summary>
    Task<AssistantQuotaResponseDto> GetStatusAsync(string userId);

    /// <summary>
    /// Registra o aceite do consentimento na versão atual. Uma versão diferente da atual (texto
    /// desatualizado na tela) é recusada com <see cref="InvalidOperationException"/>. Aceitar de novo
    /// a mesma versão mantém a data do primeiro aceite. Exige premium ativo.
    /// </summary>
    Task<AssistantQuotaResponseDto> AcceptConsentAsync(string userId, AssistantConsentRequestDto request);

    /// <summary>
    /// Confere, nesta ordem, o teto de custo do mês (<see cref="AssistantCostCapReachedException"/>),
    /// o consentimento (<see cref="AssistantConsentRequiredException"/>) e a cota do dia
    /// (<see cref="AssistantQuotaExceededException"/>). Antes da cota, libera pergunta presa em
    /// <see cref="AssistantMessageStatus.Processing"/> além do prazo. Premium e liga/desliga são
    /// conferidos antes, pelo <see cref="AssistantService"/>.
    /// </summary>
    Task EnsureCanAskAsync(string userId, AssistantSettings settings);

    /// <summary>Perguntas que ainda restam hoje (calendário de Brasília) com a cota de <paramref name="settings"/>.</summary>
    Task<int> GetRemainingQuotaAsync(string userId, AssistantSettings settings);
}

/// <summary>
/// Limites de acesso do assistente: cota diária e teto de custo mensal no calendário de Brasília,
/// consentimento LGPD e liberação de pergunta presa. Lê tudo a cada chamada, sem cache, para uma
/// alteração no Backoffice valer na pergunta seguinte.
/// </summary>
public class AssistantAccessService : IAssistantAccessService
{
    public const string DisabledReason = "disabled";
    public const string CostCapReachedReason = "cost_cap_reached";

    /// <summary>Status que consomem cota; erro e timeout do provedor não consomem.</summary>
    public static readonly IReadOnlyCollection<AssistantMessageStatus> QuotaStatuses =
        [AssistantMessageStatus.Processing, AssistantMessageStatus.Ok, AssistantMessageStatus.Refused];

    public const string OutdatedConsentMessage =
        "O termo do assistente foi atualizado. Leia a nova versão e aceite novamente.";

    private readonly IUnitOfWork _unitOfWork;
    private readonly ISubscriptionService _subscriptionService;
    private readonly AssistantOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<AssistantAccessService> _logger;

    public AssistantAccessService(
        IUnitOfWork unitOfWork,
        ISubscriptionService subscriptionService,
        AssistantOptions options,
        TimeProvider timeProvider,
        ILogger<AssistantAccessService> logger)
    {
        _unitOfWork = unitOfWork;
        _subscriptionService = subscriptionService;
        _options = options;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <summary>
    /// Tempo depois do qual uma pergunta em <see cref="AssistantMessageStatus.Processing"/> é considerada
    /// presa (queda da API no meio da resposta): o dobro do tempo limite da pergunta.
    /// </summary>
    public TimeSpan StaleProcessingAfter => TimeSpan.FromSeconds(_options.TimeoutSeconds * 2);

    public async Task<AssistantQuotaResponseDto> GetStatusAsync(string userId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        await _subscriptionService.EnsurePremiumAccessAsync(userId);

        return await BuildStatusAsync(userId);
    }

    public async Task<AssistantQuotaResponseDto> AcceptConsentAsync(string userId, AssistantConsentRequestDto request)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        await _subscriptionService.EnsurePremiumAccessAsync(userId);

        // O aceite vale para o texto que o usuário leu: versão antiga na tela não é aceita
        if (!string.Equals(request.Version?.Trim(), _options.ConsentVersion, StringComparison.Ordinal))
            throw new InvalidOperationException(OutdatedConsentMessage);

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var userSettings = await GetUserSettingsAsync(userId);

        if (userSettings is null)
        {
            await _unitOfWork.UserSettings.AddAsync(new UserSettings
            {
                UserId = userId,
                AssistantConsentAcceptedAt = now,
                AssistantConsentVersion = _options.ConsentVersion,
                CreatedAt = now,
                UpdatedAt = now
            });
        }
        else if (!HasCurrentConsent(userSettings))
        {
            userSettings.AssistantConsentAcceptedAt = now;
            userSettings.AssistantConsentVersion = _options.ConsentVersion;
            userSettings.UpdatedAt = now;
            await _unitOfWork.UserSettings.UpdateAsync(userSettings);
        }

        await _unitOfWork.SaveChangesAsync();
        _logger.LogInformation("Consentimento do assistente aceito: versão {ConsentVersion}", _options.ConsentVersion);

        return await BuildStatusAsync(userId);
    }

    public async Task EnsureCanAskAsync(string userId, AssistantSettings settings)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        ArgumentNullException.ThrowIfNull(settings);

        var now = _timeProvider.GetUtcNow();

        var monthCost = await GetMonthCostAsync(now);
        if (monthCost >= settings.MonthlyCostCapUsd)
        {
            _logger.LogWarning(
                "Assistente recusou pergunta por teto de custo: gasto do mês {MonthCostUsd} de {MonthlyCostCapUsd}",
                monthCost, settings.MonthlyCostCapUsd);
            throw new AssistantCostCapReachedException();
        }

        if (!HasCurrentConsent(await GetUserSettingsAsync(userId)))
            throw new AssistantConsentRequiredException();

        var (used, resetsAtUtc) = await CountUsedTodayAsync(userId, now);
        if (used >= settings.DailyQuota)
            throw new AssistantQuotaExceededException(settings.DailyQuota, resetsAtUtc, BuildQuotaMessage(settings.DailyQuota, resetsAtUtc));
    }

    public async Task<int> GetRemainingQuotaAsync(string userId, AssistantSettings settings)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        ArgumentNullException.ThrowIfNull(settings);

        var (used, _) = await CountUsedTodayAsync(userId, _timeProvider.GetUtcNow());
        return (int)Math.Max(0, settings.DailyQuota - used);
    }

    private async Task<AssistantQuotaResponseDto> BuildStatusAsync(string userId)
    {
        var now = _timeProvider.GetUtcNow();
        var settings = await _unitOfWork.AssistantSettings.GetAsync();
        var userSettings = await GetUserSettingsAsync(userId);
        var (used, resetsAtUtc) = await CountUsedTodayAsync(userId, now);
        var dailyQuota = settings?.DailyQuota ?? 0;

        string? unavailableReason = null;
        if (settings is null || !settings.Enabled)
            unavailableReason = DisabledReason;
        else if (await GetMonthCostAsync(now) >= settings.MonthlyCostCapUsd)
            unavailableReason = CostCapReachedReason;

        var hasConsent = HasCurrentConsent(userSettings);

        return new AssistantQuotaResponseDto
        {
            DailyQuota = dailyQuota,
            Used = (int)Math.Min(used, int.MaxValue),
            Remaining = (int)Math.Max(0, dailyQuota - used),
            ResetsAt = resetsAtUtc,
            IsAvailable = unavailableReason is null,
            UnavailableReason = unavailableReason,
            ConsentAccepted = hasConsent,
            ConsentVersion = _options.ConsentVersion,
            ConsentAcceptedAt = hasConsent ? userSettings!.AssistantConsentAcceptedAt : null
        };
    }

    /// <summary>
    /// Perguntas do dia de Brasília que consomem cota. Antes de contar, libera a pergunta presa em
    /// <see cref="AssistantMessageStatus.Processing"/> além do prazo: ela vira erro, deixa de bloquear
    /// novas perguntas e não consome cota.
    /// </summary>
    private async Task<(long Used, DateTime ResetsAtUtc)> CountUsedTodayAsync(string userId, DateTimeOffset now)
    {
        var nowUtc = now.UtcDateTime;
        var released = await _unitOfWork.AssistantMessages.ReleaseStaleQuestionsAsync(
            userId, nowUtc - StaleProcessingAfter, AssistantService.ErrorCodes.StaleProcessing, nowUtc);
        if (released > 0)
            _logger.LogWarning("Assistente liberou {ReleasedCount} pergunta(s) presa(s) em processamento", released);

        var (startUtc, endUtc) = AssistantCalendar.Day(now);
        var used = await _unitOfWork.AssistantMessages.CountUserQuestionsAsync(userId, startUtc, endUtc, QuotaStatuses);
        return (used, endUtc);
    }

    private async Task<decimal> GetMonthCostAsync(DateTimeOffset now)
    {
        var (startUtc, endUtc) = AssistantCalendar.Month(now);
        return await _unitOfWork.AssistantMessages.SumCostUsdAsync(startUtc, endUtc);
    }

    private async Task<UserSettings?> GetUserSettingsAsync(string userId)
        => (await _unitOfWork.UserSettings.GetByUserIdAsync(userId)).FirstOrDefault();

    private bool HasCurrentConsent(UserSettings? userSettings)
        => userSettings?.AssistantConsentAcceptedAt is not null
           && string.Equals(userSettings.AssistantConsentVersion, _options.ConsentVersion, StringComparison.Ordinal);

    private static string BuildQuotaMessage(int dailyQuota, DateTime resetsAtUtc)
    {
        var resetsAt = AssistantCalendar.ToBrazilTime(resetsAtUtc)
            .ToString("dd/MM/yyyy 'às' HH'h'mm", CultureInfo.InvariantCulture);
        var limit = dailyQuota switch
        {
            <= 0 => "Não há perguntas disponíveis hoje.",
            1 => "Você já usou a pergunta de hoje.",
            _ => $"Você já usou as {dailyQuota} perguntas de hoje."
        };
        return $"{limit} A cota renova em {resetsAt} (horário de Brasília).";
    }
}
