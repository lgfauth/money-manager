using MongoDB.Driver;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Interfaces;
using MoneyManager.Infrastructure.Data;

namespace MoneyManager.Infrastructure.Repositories;

public class AssistantConversationRepository : Repository<AssistantConversation>, IAssistantConversationRepository
{
    public const string CollectionName = "assistant_conversations";

    public AssistantConversationRepository(MongoContext context) : base(context, CollectionName) { }

    public async Task<(IReadOnlyList<AssistantConversation> Items, long TotalCount)> GetPageByUserAsync(string userId, int skip, int limit)
    {
        var filter = ActiveOfUser(userId);

        // Usa o índice userId + lastMessageAt decrescente
        var itemsTask = Collection
            .Find(filter)
            .SortByDescending(c => c.LastMessageAt)
            .Skip(Math.Max(0, skip))
            .Limit(Math.Max(1, limit))
            .ToListAsync();
        var countTask = Collection.CountDocumentsAsync(filter);

        await Task.WhenAll(itemsTask, countTask);
        return (await itemsTask, await countTask);
    }

    public async Task<bool> UpdateTitleAsync(string conversationId, string userId, string title, DateTime updatedAtUtc)
    {
        var result = await Collection.UpdateOneAsync(
            ById(conversationId) & ActiveOfUser(userId),
            Builders<AssistantConversation>.Update
                .Set(c => c.Title, title)
                .Set(c => c.UpdatedAt, updatedAtUtc));
        return result.MatchedCount > 0;
    }

    public async Task<bool> SoftDeleteAsync(string conversationId, string userId, DateTime updatedAtUtc)
    {
        var result = await Collection.UpdateOneAsync(
            ById(conversationId) & ActiveOfUser(userId),
            Builders<AssistantConversation>.Update
                .Set(c => c.IsDeleted, true)
                .Set(c => c.UpdatedAt, updatedAtUtc));
        return result.MatchedCount > 0;
    }

    public async Task RecordMessagesAsync(string conversationId, int addedMessages, DateTime lastMessageAtUtc)
    {
        await Collection.UpdateOneAsync(
            ById(conversationId),
            Builders<AssistantConversation>.Update
                .Inc(c => c.MessageCount, addedMessages)
                .Max(c => c.LastMessageAt, lastMessageAtUtc)
                .Set(c => c.UpdatedAt, lastMessageAtUtc));
    }

    private static FilterDefinition<AssistantConversation> ById(string conversationId)
        => Builders<AssistantConversation>.Filter.Eq(c => c.Id, conversationId);

    private static FilterDefinition<AssistantConversation> ActiveOfUser(string userId)
        => Builders<AssistantConversation>.Filter.Eq(c => c.UserId, userId)
           & Builders<AssistantConversation>.Filter.Eq(c => c.IsDeleted, false);

    public async Task<IReadOnlyList<string>> GetIdsInactiveBeforeAsync(DateTime cutoffUtc, int limit)
    {
        if (limit <= 0)
            return [];

        // Usa o índice lastMessageAt; inclui as excluídas (soft delete), que também saem na retenção
        return await Collection
            .Find(Builders<AssistantConversation>.Filter.Lt(c => c.LastMessageAt, cutoffUtc))
            .SortBy(c => c.LastMessageAt)
            .Limit(limit)
            .Project(c => c.Id)
            .ToListAsync();
    }

    public async Task<long> DeleteManyByIdsAsync(IReadOnlyCollection<string> ids)
    {
        if (ids.Count == 0)
            return 0;

        var result = await Collection.DeleteManyAsync(Builders<AssistantConversation>.Filter.In(c => c.Id, ids));
        return result.DeletedCount;
    }
}
