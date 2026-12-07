using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;

namespace MoneyManager.Domain.Interfaces;

public interface IEmailOutboxRepository : IRepository<EmailOutboxItem>
{
    /// <summary>
    /// Reserva atomicamente o item pendente mais antigo cuja próxima tentativa já venceu, mudando-o
    /// para Sending e somando uma tentativa. Dois workers nunca recebem o mesmo item.
    /// </summary>
    Task<EmailOutboxItem?> ClaimNextDueAsync(DateTime nowUtc);

    /// <summary>Indica se há item pendente com a próxima tentativa vencida.</summary>
    Task<bool> AnyDueAsync(DateTime nowUtc);

    /// <summary>Indica se há item em Sending iniciado antes de <paramref name="startedBeforeUtc"/> (preso).</summary>
    Task<bool> AnyStuckAsync(DateTime startedBeforeUtc);

    /// <summary>Marca o item em Sending como enviado e apaga os valores dos placeholders.</summary>
    Task MarkSentAsync(string id, DateTime sentAtUtc);

    /// <summary>Devolve o item em Sending para Pending, com a próxima tentativa e o motivo do erro.</summary>
    Task ScheduleRetryAsync(string id, DateTime nextAttemptAtUtc, string reason, DateTime nowUtc);

    /// <summary>Marca o item em Sending como falha definitiva e apaga os valores dos placeholders.</summary>
    Task MarkFailedAsync(string id, string reason, DateTime nowUtc);

    /// <summary>
    /// Devolve à fila, sem contar a tentativa, um item reservado que não chegou a ser enviado
    /// (desligamento do Worker no meio do ciclo).
    /// </summary>
    Task ReturnToQueueAsync(string id, DateTime nowUtc);

    /// <summary>
    /// Itens em Sending iniciados antes de <paramref name="startedBeforeUtc"/> (Worker derrubado no
    /// meio do envio): voltam para Pending ou, se já usaram <paramref name="maxAttempts"/> tentativas,
    /// viram falha definitiva com <paramref name="failureReason"/>.
    /// </summary>
    Task<EmailOutboxStuckRelease> ReleaseStuckAsync(DateTime startedBeforeUtc, int maxAttempts, string failureReason, DateTime nowUtc);

    /// <summary>Quantidade de e-mails do tipo criados para o usuário a partir de <paramref name="sinceUtc"/>.</summary>
    Task<long> CountByUserAndTypeSinceAsync(string userId, EmailType type, DateTime sinceUtc);

    /// <summary>
    /// Datas de criação dos e-mails do tipo para o usuário a partir de <paramref name="sinceUtc"/>,
    /// da mais recente para a mais antiga (base dos limites de envio e do tempo de espera).
    /// </summary>
    Task<IReadOnlyList<DateTime>> GetCreatedAtByUserAndTypeSinceAsync(string userId, EmailType type, DateTime sinceUtc);
}

/// <summary>Resultado da liberação dos itens presos.</summary>
public sealed record EmailOutboxStuckRelease(long Requeued, long Failed);
