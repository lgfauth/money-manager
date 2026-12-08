using MongoDB.Driver;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Interfaces;
using MoneyManager.Infrastructure.Data;

namespace MoneyManager.Infrastructure.Repositories;

/// <summary>
/// Pedidos de exclusão de contas inativas (especificação 015). A criação depende do índice único
/// parcial em <c>userId</c> sobre os pedidos ativos; as mudanças de situação são atualizações
/// condicionais pela situação esperada, como na fila de e-mails.
/// </summary>
public class InactiveAccountDeletionRequestRepository
    : Repository<InactiveAccountDeletionRequest>, IInactiveAccountDeletionRequestRepository
{
    public const string CollectionName = "inactive_account_deletion_requests";

    private static readonly FilterDefinitionBuilder<InactiveAccountDeletionRequest> F = Builders<InactiveAccountDeletionRequest>.Filter;
    private static readonly UpdateDefinitionBuilder<InactiveAccountDeletionRequest> U = Builders<InactiveAccountDeletionRequest>.Update;

    public InactiveAccountDeletionRequestRepository(MongoContext context) : base(context, CollectionName)
    {
    }

    public async Task<bool> TryCreateAsync(InactiveAccountDeletionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        // Todo pedido nasce pendente e ativo, para cair no índice único parcial
        request.Status = InactiveAccountDeletionRequestStatus.Pending;
        request.IsActive = true;

        try
        {
            await Collection.InsertOneAsync(request);
            return true;
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            // Já existe um pedido ativo para o usuário
            return false;
        }
    }

    public async Task<InactiveAccountDeletionRequest?> GetActiveByUserIdAsync(string userId)
        => await Collection.Find(BuildActiveByUserFilter(userId)).FirstOrDefaultAsync();

    public async Task<InactiveAccountDeletionRequest?> ClaimNextAsync(DateTime nowUtc)
    {
        var options = new FindOneAndUpdateOptions<InactiveAccountDeletionRequest>
        {
            Sort = BuildClaimSort(),
            ReturnDocument = ReturnDocument.After,
        };

        return await Collection.FindOneAndUpdateAsync(BuildPendingFilter(), BuildClaimUpdate(nowUtc), options);
    }

    public Task<bool> AnyPendingAsync()
        => Collection.Find(BuildPendingFilter()).Limit(1).AnyAsync();

    public Task<bool> AnyStuckAsync(DateTime startedBeforeUtc)
        => Collection.Find(BuildStuckFilter(startedBeforeUtc)).Limit(1).AnyAsync();

    public async Task<InactiveAccountDeletionStuckRelease> ReleaseStuckAsync(
        DateTime startedBeforeUtc, int maxAttempts, string errorType, DateTime nowUtc)
    {
        // Primeiro os que esgotaram as execuções; o restante volta para a fila
        var failed = await Collection.UpdateManyAsync(
            BuildStuckFilter(startedBeforeUtc) & F.Gte(r => r.Attempts, maxAttempts),
            BuildFailUpdate(errorType, nowUtc));

        var requeued = await Collection.UpdateManyAsync(
            BuildStuckFilter(startedBeforeUtc),
            BuildRequeueUpdate(nowUtc));

        return new InactiveAccountDeletionStuckRelease(requeued.ModifiedCount, failed.ModifiedCount);
    }

    public Task MarkDeletedEmailQueuedAsync(string id, DateTime queuedAtUtc)
        => Collection.UpdateOneAsync(
            BuildProcessingFilter(id),
            U.Set(r => r.DeletedEmailQueuedAt, queuedAtUtc).Set(r => r.UpdatedAt, queuedAtUtc));

    public Task CompleteAsync(string id, IReadOnlyDictionary<string, long> deletedCounts, long totalDeleted, DateTime nowUtc)
        => Collection.UpdateOneAsync(BuildProcessingFilter(id), BuildCompleteUpdate(deletedCounts, totalDeleted, nowUtc));

    public Task CancelAsync(string id, string cancelReason, DateTime nowUtc)
        => Collection.UpdateOneAsync(BuildProcessingFilter(id), BuildCancelUpdate(cancelReason, nowUtc));

    public Task FailAsync(string id, string errorType, DateTime nowUtc)
        => Collection.UpdateOneAsync(BuildProcessingFilter(id), BuildFailUpdate(errorType, nowUtc));

    /// <summary>Pedido ativo (<c>Pending</c> ou <c>Processing</c>) do usuário, pelo índice único parcial.</summary>
    public static FilterDefinition<InactiveAccountDeletionRequest> BuildActiveByUserFilter(string userId)
        => F.Eq(r => r.UserId, userId) & F.Eq(r => r.IsActive, true);

    /// <summary>Pedidos pendentes.</summary>
    public static FilterDefinition<InactiveAccountDeletionRequest> BuildPendingFilter()
        => F.Eq(r => r.Status, InactiveAccountDeletionRequestStatus.Pending);

    /// <summary>Mais antigo primeiro.</summary>
    public static SortDefinition<InactiveAccountDeletionRequest> BuildClaimSort()
        => Builders<InactiveAccountDeletionRequest>.Sort.Ascending(r => r.RequestedAt);

    /// <summary>Reserva: passa a Processing, marca o início e soma a execução.</summary>
    public static UpdateDefinition<InactiveAccountDeletionRequest> BuildClaimUpdate(DateTime nowUtc)
        => U.Set(r => r.Status, InactiveAccountDeletionRequestStatus.Processing)
            .Set(r => r.StartedAt, nowUtc)
            .Set(r => r.UpdatedAt, nowUtc)
            .Inc(r => r.Attempts, 1);

    /// <summary>O pedido, só enquanto estiver em Processing (quem reservou é quem conclui).</summary>
    public static FilterDefinition<InactiveAccountDeletionRequest> BuildProcessingFilter(string id)
        => F.Eq(r => r.Id, id) & F.Eq(r => r.Status, InactiveAccountDeletionRequestStatus.Processing);

    /// <summary>Pedidos em Processing iniciados antes do limite (Worker derrubado no meio da execução).</summary>
    public static FilterDefinition<InactiveAccountDeletionRequest> BuildStuckFilter(DateTime startedBeforeUtc)
        => F.Eq(r => r.Status, InactiveAccountDeletionRequestStatus.Processing) & F.Lt(r => r.StartedAt, startedBeforeUtc);

    /// <summary>Devolução de pedido preso: volta a Pending, ainda ativo.</summary>
    public static UpdateDefinition<InactiveAccountDeletionRequest> BuildRequeueUpdate(DateTime nowUtc)
        => U.Set(r => r.Status, InactiveAccountDeletionRequestStatus.Pending)
            .Set(r => r.UpdatedAt, nowUtc)
            .Unset(r => r.StartedAt);

    /// <summary>Conclusão: grava as contagens e libera o usuário para outro pedido.</summary>
    public static UpdateDefinition<InactiveAccountDeletionRequest> BuildCompleteUpdate(
        IReadOnlyDictionary<string, long> deletedCounts, long totalDeleted, DateTime nowUtc)
        => Finish(InactiveAccountDeletionRequestStatus.Completed, nowUtc)
            .Set(r => r.DeletedCounts, new Dictionary<string, long>(deletedCounts))
            .Set(r => r.TotalDeleted, totalDeleted);

    /// <summary>Cancelamento: grava o código da regra.</summary>
    public static UpdateDefinition<InactiveAccountDeletionRequest> BuildCancelUpdate(string cancelReason, DateTime nowUtc)
        => Finish(InactiveAccountDeletionRequestStatus.Cancelled, nowUtc)
            .Set(r => r.CancelReason, cancelReason);

    /// <summary>Falha: grava só o tipo do erro. Usado também nos presos que esgotaram as execuções.</summary>
    public static UpdateDefinition<InactiveAccountDeletionRequest> BuildFailUpdate(string errorType, DateTime nowUtc)
        => Finish(InactiveAccountDeletionRequestStatus.Failed, nowUtc)
            .Set(r => r.ErrorType, errorType);

    // Situação final: deixa de ser ativo (sai do índice único parcial) e registra o fim
    private static UpdateDefinition<InactiveAccountDeletionRequest> Finish(
        InactiveAccountDeletionRequestStatus status, DateTime nowUtc)
        => U.Set(r => r.Status, status)
            .Set(r => r.IsActive, false)
            .Set(r => r.FinishedAt, nowUtc)
            .Set(r => r.UpdatedAt, nowUtc);
}
