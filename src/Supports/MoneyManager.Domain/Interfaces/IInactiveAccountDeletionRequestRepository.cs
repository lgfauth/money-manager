using MoneyManager.Domain.Entities;

namespace MoneyManager.Domain.Interfaces;

/// <summary>
/// Pedidos de exclusão de contas inativas (<c>inactive_account_deletion_requests</c>, especificação
/// 015). Toda mudança de situação é uma atualização condicional (filtro pela situação esperada), então
/// dois workers nunca executam o mesmo pedido.
/// </summary>
public interface IInactiveAccountDeletionRequestRepository : IRepository<InactiveAccountDeletionRequest>
{
    /// <summary>
    /// Grava o pedido pendente. Devolve falso, sem gravar, quando o usuário já tem um pedido
    /// <c>Pending</c> ou <c>Processing</c> (índice único parcial).
    /// </summary>
    Task<bool> TryCreateAsync(InactiveAccountDeletionRequest request);

    /// <summary>Pedido <c>Pending</c> ou <c>Processing</c> do usuário; nulo se não houver.</summary>
    Task<InactiveAccountDeletionRequest?> GetActiveByUserIdAsync(string userId);

    /// <summary>
    /// Reserva atomicamente o pedido pendente mais antigo, mudando-o para Processing, marcando o início
    /// e somando uma execução.
    /// </summary>
    Task<InactiveAccountDeletionRequest?> ClaimNextAsync(DateTime nowUtc);

    /// <summary>Indica se há pedido pendente.</summary>
    Task<bool> AnyPendingAsync();

    /// <summary>Indica se há pedido em Processing iniciado antes de <paramref name="startedBeforeUtc"/> (preso).</summary>
    Task<bool> AnyStuckAsync(DateTime startedBeforeUtc);

    /// <summary>
    /// Pedidos em Processing iniciados antes de <paramref name="startedBeforeUtc"/> (Worker derrubado no
    /// meio da execução): voltam para Pending ou, se já usaram <paramref name="maxAttempts"/> execuções,
    /// falham com <paramref name="errorType"/>.
    /// </summary>
    Task<InactiveAccountDeletionStuckRelease> ReleaseStuckAsync(
        DateTime startedBeforeUtc, int maxAttempts, string errorType, DateTime nowUtc);

    /// <summary>Registra, no pedido em Processing, que o e-mail de conta excluída foi enfileirado.</summary>
    Task MarkDeletedEmailQueuedAsync(string id, DateTime queuedAtUtc);

    /// <summary>Conclui o pedido em Processing com as contagens por coleção e o total.</summary>
    Task CompleteAsync(string id, IReadOnlyDictionary<string, long> deletedCounts, long totalDeleted, DateTime nowUtc);

    /// <summary>Cancela o pedido em Processing com o código da regra de elegibilidade.</summary>
    Task CancelAsync(string id, string cancelReason, DateTime nowUtc);

    /// <summary>Marca o pedido em Processing como falha, só com o tipo do erro.</summary>
    Task FailAsync(string id, string errorType, DateTime nowUtc);
}

/// <summary>Resultado da liberação dos pedidos presos.</summary>
public sealed record InactiveAccountDeletionStuckRelease(long Requeued, long Failed);
