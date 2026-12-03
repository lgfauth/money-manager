using MoneyManager.Domain.Entities;

namespace MoneyManager.Domain.Interfaces;

public interface IAccountStatementImportRepository : IRepository<AccountStatementImport>
{
    /// <summary>Importação do usuário pelo id (não excluída); null se não existir ou for de outro usuário.</summary>
    Task<AccountStatementImport?> GetByIdForUserAsync(string userId, string importId);

    /// <summary>Importações mais recentes do usuário (não excluídas), da mais nova para a mais antiga.</summary>
    Task<IEnumerable<AccountStatementImport>> GetRecentByUserAsync(string userId, int limit);

    /// <summary>Job ativo (Queued ou Processing) do usuário para a conta, se houver.</summary>
    Task<AccountStatementImport?> GetActiveByAccountAsync(string userId, string accountId);

    /// <summary>
    /// Importações confirmadas da conta cujo período do extrato se sobrepõe a
    /// [<paramref name="periodStart"/>, <paramref name="periodEnd"/>] (dias inclusivos), da mais recente para a mais antiga.
    /// </summary>
    Task<IEnumerable<AccountStatementImport>> GetConfirmedOverlappingAsync(
        string userId, string accountId, DateTime periodStart, DateTime periodEnd);

    /// <summary>
    /// Troca atômica <c>AwaitingReview</c> → <c>Confirming</c> da importação do usuário, só se ela ainda estiver na
    /// versão <paramref name="expectedVersion"/> (incrementa a versão). Falso quando outro pedido já mudou o job
    /// (duplo clique, outra aba ou nova confirmação).
    /// </summary>
    Task<bool> TryStartConfirmingAsync(string userId, string importId, int expectedVersion, DateTime nowUtc);

    /// <summary>
    /// Reserva atomicamente o job Queued mais antigo, mudando-o para Processing.
    /// Dois workers nunca recebem o mesmo job.
    /// </summary>
    Task<AccountStatementImport?> ClaimNextQueuedAsync(DateTime nowUtc);

    /// <summary>Indica se há algum job Queued (não excluído) aguardando o Worker.</summary>
    Task<bool> AnyQueuedAsync();

    /// <summary>Jobs em Processing iniciados antes de <paramref name="startedBeforeUtc"/> (presos).</summary>
    Task<IEnumerable<AccountStatementImport>> GetStuckProcessingAsync(DateTime startedBeforeUtc);

    /// <summary>Jobs Queued criados antes de <paramref name="createdBeforeUtc"/> (antigos demais para processar).</summary>
    Task<IEnumerable<AccountStatementImport>> GetQueuedCreatedBeforeAsync(DateTime createdBeforeUtc);
}
