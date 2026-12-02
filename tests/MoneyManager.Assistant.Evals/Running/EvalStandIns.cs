using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.DTOs.Response;
using MoneyManager.Application.Services;
using MoneyManager.Application.Services.Assistant;
using MoneyManager.Domain.Entities;

namespace MoneyManager.Assistant.Evals.Running;

/// <summary>Relógio parado na data da seed: "este mês" e "ontem" são sempre os mesmos.</summary>
public sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}

/// <summary>
/// Sem cota diária, teto de custo nem consentimento: a avaliação faz 32 perguntas seguidas com o
/// mesmo usuário. O resto do <see cref="AssistantService"/> (prompt ativo, loop, ferramentas,
/// gravação) é o de produção.
/// </summary>
public sealed class EvalAccessService : IAssistantAccessService
{
    public Task<AssistantQuotaResponseDto> GetStatusAsync(string userId)
        => throw new NotSupportedException("Não usado na avaliação.");

    public Task<AssistantQuotaResponseDto> AcceptConsentAsync(string userId, AssistantConsentRequestDto request)
        => throw new NotSupportedException("Não usado na avaliação.");

    public Task EnsureCanAskAsync(string userId, AssistantSettings settings) => Task.CompletedTask;

    public Task<int> GetRemainingQuotaAsync(string userId, AssistantSettings settings) => Task.FromResult(0);
}

/// <summary>O usuário de teste é tratado como premium; o resto da assinatura não é usado.</summary>
public sealed class EvalSubscriptionService : ISubscriptionService
{
    public Task EnsurePremiumAccessAsync(string userId) => Task.CompletedTask;

    public Task<SubscriptionResponseDto> InitializeFreeAsync(string userId) => throw NotUsed();
    public Task<SubscriptionResponseDto> ActivateTrialAsync(string userId) => throw NotUsed();
    public Task<CreateSubscriptionResponseDto> CreateAsync(string userId, CreateSubscriptionRequestDto request) => throw NotUsed();
    public Task HandlePaymentWebhookAsync(string rawPayload, IDictionary<string, string> headers) => throw NotUsed();
    public Task CancelAsync(string userId) => throw NotUsed();
    public Task<SubscriptionResponseDto> GetByUserIdAsync(string userId) => throw NotUsed();
    public Task<IReadOnlyList<AdminUserSubscriptionResponseDto>> GetAllForAdminAsync(int page, int pageSize) => throw NotUsed();
    public Task<AdminUserSubscriptionResponseDto> ActivatePremiumManuallyAsync(string userId, int durationDays, string adminUserId) => throw NotUsed();
    public Task<AdminUserSubscriptionResponseDto> RevokePremiumManuallyAsync(string userId) => throw NotUsed();

    private static NotSupportedException NotUsed() => new("Não usado na avaliação.");
}

/// <summary>Guarda os eventos do streaming; o fim (done ou error) traz o id da resposta gravada.</summary>
public sealed class CollectingEventWriter : IAssistantEventWriter
{
    public List<AssistantStreamEvent> Events { get; } = [];

    public string? MessageId => Events.Select(item => item switch
    {
        AssistantDoneEvent done => done.MessageId,
        AssistantErrorEvent error => error.MessageId,
        _ => null
    }).LastOrDefault(id => id is not null);

    public Task OpenAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task WriteAsync(AssistantStreamEvent streamEvent, CancellationToken cancellationToken)
    {
        Events.Add(streamEvent);
        return Task.CompletedTask;
    }
}
