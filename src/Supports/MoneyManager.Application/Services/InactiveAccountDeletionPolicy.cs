using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;

namespace MoneyManager.Application.Services;

/// <summary>Situação de uma conta para a exclusão por inatividade (especificação 015).</summary>
public enum InactiveAccountDeletionEligibility
{
    /// <summary>A conta pode ser excluída.</summary>
    Eligible,

    /// <summary>Usuário inexistente ou excluído.</summary>
    UserNotFound,

    /// <summary>Plano premium com assinatura em <c>Trial</c>, <c>Active</c> ou <c>PastDue</c>.</summary>
    PremiumActive,

    /// <summary>Houve aviso de ausência em um ciclo anterior, mas o usuário voltou a acessar depois dele.</summary>
    ReturnedAfterNotice,

    /// <summary>O aviso final do ciclo atual não foi enviado.</summary>
    FinalNoticeNotSent,

    /// <summary>O aviso final foi enviado, mas o prazo para a exclusão ainda não terminou.</summary>
    GracePeriodNotOver,
}

/// <summary>
/// Resultado da regra: a situação e, quando há aviso final no ciclo atual, a data a partir da qual a
/// conta pode ser excluída (gravada no envio do aviso final).
/// </summary>
public sealed record InactiveAccountDeletionDecision(
    InactiveAccountDeletionEligibility Eligibility,
    DateTime? DeletionEligibleAt)
{
    public bool IsEligible => Eligibility == InactiveAccountDeletionEligibility.Eligible;
}

/// <summary>
/// Fatos já resolvidos que a regra avalia. Permite aplicar a mesma regra onde não há as entidades
/// completas, como na agregação da listagem de uso, que só devolve as datas do ciclo atual.
/// </summary>
/// <param name="UserExists">O usuário existe e não está excluído.</param>
/// <param name="PremiumInForce">Tem premium em vigor (<see cref="InactiveAccountDeletionPolicy.IsPremiumInForce"/>).</param>
/// <param name="NoticeFromPreviousCycle">Há lembrete ou aviso final de um ciclo anterior: a pessoa voltou a acessar depois dele.</param>
/// <param name="FinalNoticeSentAt">Aviso final do ciclo atual; nulo se não houve.</param>
/// <param name="DeletionEligibleAt">Data gravada com o aviso final do ciclo atual; nula se não houver.</param>
public sealed record InactiveAccountDeletionFacts(
    bool UserExists,
    bool PremiumInForce,
    bool NoticeFromPreviousCycle,
    DateTime? FinalNoticeSentAt,
    DateTime? DeletionEligibleAt);

/// <summary>
/// Regra da exclusão de contas inativas pelo admin (especificação 015), em um lugar só: usada na
/// listagem de uso, no detalhe do usuário, no pedido de exclusão e de novo no Worker, antes de
/// apagar. Não há exceção: a conta só pode ser excluída quando, nesta ordem de verificação,
/// <list type="number">
/// <item>o usuário existe e não está excluído;</item>
/// <item>não tem premium em vigor (a mesma regra da seleção dos avisos de ausência);</item>
/// <item>o aviso final foi enviado no ciclo de inatividade atual
/// (<see cref="UserInactivityNotice.IsSameCycle"/>): com aviso de um ciclo anterior, o usuário
/// voltou a acessar;</item>
/// <item>a data gravada em <see cref="UserInactivityNotice.DeletionEligibleAt"/> já chegou
/// (no próprio instante, a conta já é elegível).</item>
/// </list>
/// </summary>
public static class InactiveAccountDeletionPolicy
{
    /// <summary>Situação da conta em <paramref name="nowUtc"/>, a partir das entidades.</summary>
    /// <param name="user">Usuário; nulo se não existir.</param>
    /// <param name="referenceUtc">Referência de inatividade atual (<see cref="ResolveReference"/>); nula se não houver.</param>
    /// <param name="notice">Controle dos avisos de ausência, de qualquer ciclo; nulo se não houver.</param>
    /// <param name="subscription">Assinatura do usuário; nula se não houver.</param>
    /// <param name="nowUtc">Momento da verificação.</param>
    public static InactiveAccountDeletionDecision Evaluate(
        User? user,
        DateTime? referenceUtc,
        UserInactivityNotice? notice,
        Subscription? subscription,
        DateTime nowUtc)
        => Evaluate(BuildFacts(user, referenceUtc, notice, subscription), nowUtc);

    /// <summary>Situação da conta em <paramref name="nowUtc"/>, a partir dos fatos já resolvidos.</summary>
    public static InactiveAccountDeletionDecision Evaluate(InactiveAccountDeletionFacts facts, DateTime nowUtc)
    {
        ArgumentNullException.ThrowIfNull(facts);

        if (!facts.UserExists)
            return Decision(InactiveAccountDeletionEligibility.UserNotFound);

        if (facts.PremiumInForce)
            return Decision(InactiveAccountDeletionEligibility.PremiumActive);

        if (facts.NoticeFromPreviousCycle)
            return Decision(InactiveAccountDeletionEligibility.ReturnedAfterNotice);

        // O aviso final e a data da exclusão são gravados juntos; sem a data, o aviso não vale
        if (!facts.FinalNoticeSentAt.HasValue || facts.DeletionEligibleAt is not { } eligibleAt)
            return Decision(InactiveAccountDeletionEligibility.FinalNoticeNotSent);

        return nowUtc >= eligibleAt
            ? new InactiveAccountDeletionDecision(InactiveAccountDeletionEligibility.Eligible, eligibleAt)
            : new InactiveAccountDeletionDecision(InactiveAccountDeletionEligibility.GracePeriodNotOver, eligibleAt);
    }

    /// <summary>
    /// Fatos da regra a partir das entidades. As datas do controle só valem no ciclo atual; de um
    /// ciclo anterior, só importa se houve algum aviso.
    /// </summary>
    public static InactiveAccountDeletionFacts BuildFacts(
        User? user,
        DateTime? referenceUtc,
        UserInactivityNotice? notice,
        Subscription? subscription)
    {
        var userExists = user is { IsDeleted: false };
        var premium = IsPremiumInForce(subscription);

        if (notice is null || referenceUtc is not { } reference)
            return new InactiveAccountDeletionFacts(userExists, premium, false, null, null);

        if (!notice.IsSameCycle(reference))
        {
            var hadNotice = notice.ReminderSentAt.HasValue || notice.FinalNoticeSentAt.HasValue;
            return new InactiveAccountDeletionFacts(userExists, premium, hadNotice, null, null);
        }

        return new InactiveAccountDeletionFacts(
            userExists, premium, false, notice.FinalNoticeSentAt, notice.DeletionEligibleAt);
    }

    /// <summary>
    /// Referência de inatividade, como na seleção dos avisos de ausência: o último acesso da
    /// presença; sem presença, a referência do ciclo já registrado; sem ciclo, o marco de entrada da
    /// presença em produção (<paramref name="fallbackReferenceUtc"/>). Nula se não houver nenhuma.
    /// </summary>
    public static DateTime? ResolveReference(
        UserPresence? presence, UserInactivityNotice? notice, DateTime? fallbackReferenceUtc)
        => presence?.LastAccessAt ?? notice?.CycleAccessAt ?? fallbackReferenceUtc;

    /// <summary>
    /// Premium em vigor: plano <c>Premium</c> em <c>Trial</c>, <c>Active</c> ou <c>PastDue</c>, sem
    /// estar excluída. <c>Expired</c> e <c>Cancelled</c> não bloqueiam.
    /// </summary>
    public static bool IsPremiumInForce(Subscription? subscription)
        => subscription is { IsDeleted: false, Plan: PlanType.Premium }
            && subscription.Status is SubscriptionStatus.Trial or SubscriptionStatus.Active or SubscriptionStatus.PastDue;

    private static InactiveAccountDeletionDecision Decision(InactiveAccountDeletionEligibility eligibility)
        => new(eligibility, null);
}
