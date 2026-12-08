using MoneyManager.Domain.Entities;

namespace MoneyManager.Domain.Interfaces;

/// <summary>
/// Controle dos avisos de ausência (<c>user_inactivity_notices</c>) e seleção dos candidatos. As
/// reservas são updates condicionais com upsert sobre o índice único em <c>userId</c>: só uma
/// execução consegue reservar o lembrete ou o aviso final de um ciclo.
/// </summary>
public interface IUserInactivityNoticeRepository : IRepository<UserInactivityNotice>
{
    /// <summary>
    /// Usuários com aviso devido, em uma única agregação a partir de <c>users</c>: os primeiros
    /// <see cref="InactivityNoticeCandidateQuery.Limit"/> (avisos finais primeiro, depois a
    /// referência mais antiga) e o total devido.
    /// </summary>
    Task<InactivityNoticeCandidatePage> GetCandidatesAsync(InactivityNoticeCandidateQuery query);

    /// <summary>
    /// Reserva o lembrete do ciclo: grava <c>reminderSentAt</c> e a referência do ciclo, apagando as
    /// datas de um ciclo anterior. Devolve falso se o lembrete ou o aviso final deste ciclo já
    /// estiverem gravados (outra execução reservou antes).
    /// </summary>
    Task<bool> TryReserveReminderAsync(string userId, DateTime cycleAccessAtUtc, DateTime sentAtUtc);

    /// <summary>
    /// Reserva o aviso final do ciclo: grava <c>finalNoticeSentAt</c>, <c>deletionEligibleAt</c> e a
    /// referência do ciclo; o lembrete gravado só é mantido se for do mesmo ciclo. Devolve falso se
    /// o aviso final deste ciclo já estiver gravado.
    /// </summary>
    Task<bool> TryReserveFinalNoticeAsync(string userId, DateTime cycleAccessAtUtc, DateTime sentAtUtc, DateTime deletionEligibleAtUtc);

    /// <summary>Desfaz a reserva do lembrete feita em <paramref name="sentAtUtc"/> (o e-mail não entrou na fila).</summary>
    Task ReleaseReminderAsync(string userId, DateTime sentAtUtc);

    /// <summary>Desfaz a reserva do aviso final feita em <paramref name="sentAtUtc"/> (o e-mail não entrou na fila).</summary>
    Task ReleaseFinalNoticeAsync(string userId, DateTime sentAtUtc);
}

/// <summary>
/// Limites da seleção dos candidatos, já calculados pela Application. Todas as datas são UTC e os
/// limites são inclusivos (referência ou lembrete <c>&lt;=</c> o limite).
/// </summary>
public sealed class InactivityNoticeCandidateQuery
{
    /// <summary>Lembrete devido com referência até este instante (agora − dias do lembrete).</summary>
    public DateTime ReminderReferenceAtOrBeforeUtc { get; init; }

    /// <summary>Aviso final devido com referência até este instante (agora − dias do aviso final).</summary>
    public DateTime FinalNoticeReferenceAtOrBeforeUtc { get; init; }

    /// <summary>Com lembrete no ciclo, o aviso final espera o lembrete chegar a este instante (agora − intervalo mínimo).</summary>
    public DateTime ReminderSentAtOrBeforeUtc { get; init; }

    /// <summary>
    /// Referência de quem não tem presença nem ciclo registrado: a presença mais antiga da base.
    /// Vazia quando não há nenhuma presença; aí quem não tem registro fica de fora.
    /// </summary>
    public DateTime? FallbackReferenceUtc { get; init; }

    /// <summary>Quantos candidatos devolver.</summary>
    public int Limit { get; init; }
}

/// <summary>Usuário com aviso devido e o que a regra precisa para confirmar o tipo.</summary>
public sealed class InactivityNoticeCandidate
{
    public string UserId { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Email { get; init; } = string.Empty;

    /// <summary>Referência de inatividade atual.</summary>
    public DateTime ReferenceUtc { get; init; }

    /// <summary>Se a pessoa desativou os lembretes nas configurações.</summary>
    public bool RemindersDisabled { get; init; }

    /// <summary>Controle de avisos gravado, de qualquer ciclo, ou nulo se não houver.</summary>
    public UserInactivityNotice? Notice { get; init; }
}

/// <summary>Candidatos até o limite e o total devido (o que passou do limite fica para a próxima execução).</summary>
public sealed class InactivityNoticeCandidatePage
{
    public IReadOnlyList<InactivityNoticeCandidate> Items { get; init; } = [];
    public long TotalDue { get; init; }
}
