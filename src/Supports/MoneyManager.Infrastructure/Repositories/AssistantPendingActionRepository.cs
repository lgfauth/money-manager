using MongoDB.Bson;
using MongoDB.Driver;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Interfaces;
using MoneyManager.Infrastructure.Data;

namespace MoneyManager.Infrastructure.Repositories;

public class AssistantPendingActionRepository : Repository<AssistantPendingAction>, IAssistantPendingActionRepository
{
    public const string CollectionName = "assistant_pending_actions";

    public AssistantPendingActionRepository(MongoContext context) : base(context, CollectionName) { }

    public async Task<IReadOnlyList<AssistantPendingAction>> GetByIdsAsync(string userId, IReadOnlyCollection<string> ids)
    {
        var validIds = ids.Where(id => ObjectId.TryParse(id, out _)).Distinct().ToList();
        if (validIds.Count == 0)
            return [];

        var filter = Builders<AssistantPendingAction>.Filter.And(
            Builders<AssistantPendingAction>.Filter.In(a => a.Id, validIds),
            Builders<AssistantPendingAction>.Filter.Eq(a => a.UserId, userId));

        return await Collection.Find(filter).ToListAsync();
    }

    public async Task<bool> TryChangeStatusAsync(
        string id,
        string userId,
        AssistantPendingActionStatus from,
        AssistantPendingActionStatus to,
        DateTime? resolvedAtUtc,
        DateTime nowUtc,
        DateTime? notExpiredAtUtc)
    {
        if (!ObjectId.TryParse(id, out _))
            return false;

        var filters = new List<FilterDefinition<AssistantPendingAction>>
        {
            Builders<AssistantPendingAction>.Filter.Eq(a => a.Id, id),
            Builders<AssistantPendingAction>.Filter.Eq(a => a.UserId, userId),
            Builders<AssistantPendingAction>.Filter.Eq(a => a.Status, from),
        };
        if (notExpiredAtUtc is { } instant)
            filters.Add(Builders<AssistantPendingAction>.Filter.Gt(a => a.ExpiresAt, instant));

        // Filtro e atualização numa só operação: duas confirmações simultâneas não gravam duas vezes
        var update = Builders<AssistantPendingAction>.Update
            .Set(a => a.Status, to)
            .Set(a => a.ResolvedAt, resolvedAtUtc)
            .Set(a => a.UpdatedAt, nowUtc);

        var result = await Collection.UpdateOneAsync(Builders<AssistantPendingAction>.Filter.And(filters), update);
        return result.ModifiedCount > 0;
    }

    public async Task UpdateItemsAsync(string id, string userId, IReadOnlyList<AssistantRecategorizationItem> items, DateTime updatedAtUtc)
    {
        if (!ObjectId.TryParse(id, out _))
            return;

        var filter = Builders<AssistantPendingAction>.Filter.And(
            Builders<AssistantPendingAction>.Filter.Eq(a => a.Id, id),
            Builders<AssistantPendingAction>.Filter.Eq(a => a.UserId, userId));

        // Só os itens e a data: a situação do lote é trocada à parte, de forma atômica
        var update = Builders<AssistantPendingAction>.Update
            .Set(a => a.Items, items.ToList())
            .Set(a => a.UpdatedAt, updatedAtUtc);

        await Collection.UpdateOneAsync(filter, update);
    }

    public async Task<long> DeleteByConversationIdsAsync(IReadOnlyCollection<string> conversationIds)
    {
        if (conversationIds.Count == 0)
            return 0;

        // Usa o índice conversationId
        var result = await Collection.DeleteManyAsync(
            Builders<AssistantPendingAction>.Filter.In(a => a.ConversationId, conversationIds));
        return result.DeletedCount;
    }
}
