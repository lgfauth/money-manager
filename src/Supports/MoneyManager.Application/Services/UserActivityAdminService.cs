using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.DTOs.Response;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Interfaces;

namespace MoneyManager.Application.Services;

public interface IUserActivityAdminService
{
    /// <summary>
    /// Uso dos usuários não excluídos para o Backoffice (requisição já validada por
    /// <c>UserActivityListRequestValidator</c>): página filtrada pela faixa e pela busca, com o
    /// resumo e a data do registro de presença mais antigo.
    /// </summary>
    Task<UserActivityListResponseDto> GetUserActivityAsync(UserActivityListRequestDto request);
}

/// <summary>
/// Página de uso dos usuários no Backoffice (especificação 012). As faixas usam
/// <c>lastAccessAt</c> com limites fechados no lado mais recente, então exatamente 30, 45 ou 60
/// dias caem em uma só faixa: últimos 30 = acesso a partir de agora − 30d; 30 a 45 = de agora − 45d
/// (inclusivo) a agora − 30d (exclusivo); 45 a 60 = de agora − 60d a agora − 45d; mais de 60 =
/// antes de agora − 60d. Quem não tem presença só aparece em "sem registro" e em "todos".
/// "Aviso final enviado" lista quem recebeu o aviso final de ausência do ciclo atual (especificação
/// 014), de quem pode ser excluído primeiro para o último. As datas dos avisos de cada usuário só
/// aparecem quando são do ciclo atual. Cada item traz a situação para a exclusão por inatividade
/// (especificação 015) pela <see cref="InactiveAccountDeletionPolicy"/>, a mesma regra do detalhe do
/// usuário.
/// </summary>
public class UserActivityAdminService : IUserActivityAdminService
{
    public const string RangeAll = "all";
    public const string RangeLast30 = "last30";
    public const string Range30To45 = "30to45";
    public const string Range45To60 = "45to60";
    public const string RangeOver60 = "over60";
    public const string RangeNoRecord = "noRecord";
    public const string RangeFinalNoticeSent = "finalNoticeSent";

    private readonly IUnitOfWork _unitOfWork;
    private readonly TimeProvider _timeProvider;

    public UserActivityAdminService(IUnitOfWork unitOfWork, TimeProvider timeProvider)
    {
        _unitOfWork = unitOfWork;
        _timeProvider = timeProvider;
    }

    public async Task<UserActivityListResponseDto> GetUserActivityAsync(UserActivityListRequestDto request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var search = string.IsNullOrWhiteSpace(request.Search) ? null : request.Search.Trim();

        var page = await _unitOfWork.UserPresences.GetUserActivityForAdminAsync(
            BuildFilter(request.Range, search, now),
            BuildSummaryLimits(now),
            (request.Page - 1) * request.PageSize,
            request.PageSize);
        var noRecordSince = await _unitOfWork.UserPresences.GetOldestPresenceCreatedAtAsync();

        var items = new List<UserActivityItemResponseDto>(page.Items.Count);
        foreach (var record in page.Items)
        {
            // Plano só dos usuários da página, como na listagem de assinaturas
            var subscription = await _unitOfWork.Subscriptions.GetByUserIdAsync(record.UserId);
            items.Add(MapItem(record, subscription, now));
        }

        return new UserActivityListResponseDto
        {
            Items = items,
            TotalCount = (int)page.Total,
            Page = request.Page,
            PageSize = request.PageSize,
            NoRecordSince = noRecordSince,
            Summary = new UserActivitySummaryResponseDto
            {
                TotalUsers = (int)page.Summary.Total,
                AccessedLast7Days = (int)page.Summary.Last7Days,
                AccessedLast30Days = (int)page.Summary.Last30Days,
                WithoutAccessOver45Days = (int)page.Summary.Over45Days,
                WithoutAccessOver60Days = (int)page.Summary.Over60Days,
                WithoutRecord = (int)page.Summary.WithoutPresence,
            },
        };
    }

    /// <summary>Filtro do repositório para a faixa pedida; faixa ausente equivale a "todos".</summary>
    public static UserActivityAdminFilter BuildFilter(string? range, string? search, DateTime nowUtc) => range switch
    {
        RangeLast30 => new() { Search = search, LastAccessFromUtc = nowUtc.AddDays(-30) },
        Range30To45 => new() { Search = search, LastAccessFromUtc = nowUtc.AddDays(-45), LastAccessBeforeUtc = nowUtc.AddDays(-30) },
        Range45To60 => new() { Search = search, LastAccessFromUtc = nowUtc.AddDays(-60), LastAccessBeforeUtc = nowUtc.AddDays(-45) },
        RangeOver60 => new() { Search = search, LastAccessBeforeUtc = nowUtc.AddDays(-60) },
        RangeNoRecord => new() { Search = search, OnlyWithoutPresence = true },
        RangeFinalNoticeSent => new() { Search = search, OnlyFinalNoticeSent = true },
        null or RangeAll => new() { Search = search },
        _ => throw new ArgumentException($"Faixa desconhecida: {range}", nameof(range)),
    };

    /// <summary>Limites do resumo, coerentes com as faixas da listagem.</summary>
    public static UserActivitySummaryLimits BuildSummaryLimits(DateTime nowUtc) => new()
    {
        Last7DaysFromUtc = nowUtc.AddDays(-7),
        Last30DaysFromUtc = nowUtc.AddDays(-30),
        Over45DaysBeforeUtc = nowUtc.AddDays(-45),
        Over60DaysBeforeUtc = nowUtc.AddDays(-60),
    };

    /// <summary>Dias completos (períodos de 24 h) desde o último acesso; nunca negativo.</summary>
    public static int DaysWithoutAccess(DateTime lastAccessAtUtc, DateTime nowUtc)
        => Math.Max(0, (int)Math.Floor((nowUtc - lastAccessAtUtc).TotalDays));

    /// <summary>
    /// Situação da conta pela regra da exclusão de inativos. A listagem só tem usuários não
    /// excluídos e as datas do aviso já filtradas pelo ciclo atual.
    /// </summary>
    public static InactiveAccountDeletionDecision EvaluateDeletion(
        UserActivityAdminRecord record, Domain.Entities.Subscription? subscription, DateTime nowUtc)
        => InactiveAccountDeletionPolicy.Evaluate(
            new InactiveAccountDeletionFacts(
                UserExists: true,
                PremiumInForce: InactiveAccountDeletionPolicy.IsPremiumInForce(subscription),
                NoticeFromPreviousCycle: record.NoticeFromPreviousCycle,
                FinalNoticeSentAt: record.FinalNoticeSentAt,
                DeletionEligibleAt: record.DeletionEligibleAt),
            nowUtc);

    private static UserActivityItemResponseDto MapItem(
        UserActivityAdminRecord record, Domain.Entities.Subscription? subscription, DateTime nowUtc)
    {
        var presence = record.Presence;
        return new UserActivityItemResponseDto
        {
            UserId = record.UserId,
            DisplayName = string.IsNullOrWhiteSpace(record.FullName) ? record.Name : record.FullName.Trim(),
            Email = record.Email,
            UserCreatedAt = record.UserCreatedAt,
            Plan = subscription?.Plan.ToString() ?? PlanType.Free.ToString(),
            SubscriptionStatus = subscription?.Status.ToString() ?? Domain.Enums.SubscriptionStatus.Expired.ToString(),
            IsPremiumActive = subscription?.IsPremiumActive() ?? false,
            HasPresence = presence is not null,
            LoginCount = presence?.LoginCount,
            ActiveDaysCount = presence?.ActiveDaysCount,
            FirstLoginAt = presence?.FirstLoginAt,
            LastLoginAt = presence?.LastLoginAt,
            LastAccessAt = presence?.LastAccessAt,
            LastPlatform = presence?.LastPlatform.ToString(),
            DaysWithoutAccess = presence is null ? null : DaysWithoutAccess(presence.LastAccessAt, nowUtc),
            ReminderSentAt = record.ReminderSentAt,
            FinalNoticeSentAt = record.FinalNoticeSentAt,
            DeletionEligibleAt = record.DeletionEligibleAt,
            InactivityRemindersDisabledAt = record.InactivityRemindersDisabledAt,
            DeletionEligibility = EvaluateDeletion(record, subscription, nowUtc).Eligibility.ToString(),
            DeletionRequestStatus = record.LatestDeletionRequest is { } request
                ? new UserActivityDeletionRequestStatusResponseDto
                {
                    Status = request.Status.ToString(),
                    RequestedAt = request.RequestedAt,
                    FinishedAt = request.FinishedAt,
                    CancelReason = request.CancelReason,
                    ErrorType = request.ErrorType,
                }
                : null,
        };
    }
}
