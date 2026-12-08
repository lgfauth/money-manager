using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Interfaces;

namespace MoneyManager.Application.Services;

/// <summary>Aviso de ausência devido a um usuário.</summary>
public enum InactivityNoticeKind
{
    None,
    Reminder,
    FinalNotice,
}

/// <summary>
/// Regra dos avisos de ausência (especificação 014), em um lugar só: a decisão por usuário
/// (<see cref="Decide"/>) e os limites de data da seleção no banco (<see cref="BuildQuery"/>), que o
/// repositório aplica com as mesmas comparações. Os marcos são contados em tempo corrido a partir da
/// referência: 45 dias = referência até agora − 45 dias.
/// <list type="bullet">
/// <item>Ciclo: as datas gravadas valem só se a referência não for posterior à do ciclo
/// (<see cref="UserInactivityNotice.IsSameCycle"/>); voltar a acessar começa um ciclo novo.</item>
/// <item>Aviso final: referência com os dias do aviso final, sem aviso no ciclo e, se houve
/// lembrete no ciclo, lembrete com pelo menos o intervalo mínimo. Sem lembrete no ciclo, vai direto
/// só para quem desativou os lembretes; quem tem lembretes ativos recebe primeiro o lembrete.</item>
/// <item>Lembrete: referência com os dias do lembrete, nada enviado no ciclo e lembretes ativos.</item>
/// </list>
/// </summary>
public static class InactivityNoticePolicy
{
    /// <summary>Aviso devido ao usuário com a referência, o controle gravado e a preferência informados.</summary>
    public static InactivityNoticeKind Decide(
        DateTime referenceUtc,
        UserInactivityNotice? notice,
        bool remindersDisabled,
        InactivityNoticeSettings settings,
        DateTime nowUtc)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var limits = BuildQuery(settings, nowUtc, fallbackReferenceUtc: null);
        var sameCycle = notice is not null && notice.IsSameCycle(referenceUtc);
        var reminderSentAt = sameCycle ? notice!.ReminderSentAt : null;
        var finalSent = sameCycle && notice!.FinalNoticeSentAt.HasValue;

        if (finalSent)
            return InactivityNoticeKind.None;

        if (referenceUtc <= limits.FinalNoticeReferenceAtOrBeforeUtc)
        {
            var finalDue = reminderSentAt is { } sentAt
                ? sentAt <= limits.ReminderSentAtOrBeforeUtc
                : remindersDisabled;
            if (finalDue)
                return InactivityNoticeKind.FinalNotice;
        }

        if (!reminderSentAt.HasValue && !remindersDisabled && referenceUtc <= limits.ReminderReferenceAtOrBeforeUtc)
            return InactivityNoticeKind.Reminder;

        return InactivityNoticeKind.None;
    }

    /// <summary>Limites de data da seleção dos candidatos em <paramref name="nowUtc"/>.</summary>
    public static InactivityNoticeCandidateQuery BuildQuery(
        InactivityNoticeSettings settings, DateTime nowUtc, DateTime? fallbackReferenceUtc)
    {
        ArgumentNullException.ThrowIfNull(settings);

        return new InactivityNoticeCandidateQuery
        {
            ReminderReferenceAtOrBeforeUtc = nowUtc.AddDays(-settings.ReminderDays),
            FinalNoticeReferenceAtOrBeforeUtc = nowUtc.AddDays(-settings.FinalNoticeDays),
            ReminderSentAtOrBeforeUtc = nowUtc.AddDays(-settings.MinDaysBetweenNotices),
            FallbackReferenceUtc = fallbackReferenceUtc,
            Limit = settings.MaxEmailsPerRun,
        };
    }

    /// <summary>A partir de quando a conta pode ser excluída: data do aviso final + prazo configurado.</summary>
    public static DateTime GetDeletionEligibleAt(InactivityNoticeSettings settings, DateTime finalNoticeSentAtUtc)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return finalNoticeSentAtUtc.AddDays(settings.DeletionGraceDays);
    }

    /// <summary>Dias completos sem acesso, para o texto do e-mail.</summary>
    public static int GetDaysWithoutAccess(DateTime referenceUtc, DateTime nowUtc)
        => Math.Max(0, (int)Math.Floor((nowUtc - referenceUtc).TotalDays));
}
