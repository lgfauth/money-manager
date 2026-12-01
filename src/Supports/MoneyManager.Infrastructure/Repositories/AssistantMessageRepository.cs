using MongoDB.Driver;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Interfaces;
using MoneyManager.Infrastructure.Data;

namespace MoneyManager.Infrastructure.Repositories;

public class AssistantMessageRepository : Repository<AssistantMessage>, IAssistantMessageRepository
{
    public const string CollectionName = "assistant_messages";

    public AssistantMessageRepository(MongoContext context) : base(context, CollectionName) { }

    public async Task<IReadOnlyList<AssistantMessage>> GetRecentByConversationAsync(string userId, string conversationId, int limit)
    {
        if (limit <= 0)
            return [];

        var filter = Builders<AssistantMessage>.Filter.And(
            Builders<AssistantMessage>.Filter.Eq(m => m.ConversationId, conversationId),
            Builders<AssistantMessage>.Filter.Eq(m => m.UserId, userId),
            Builders<AssistantMessage>.Filter.Eq(m => m.IsDeleted, false));

        // Usa o índice conversationId + createdAt; busca as mais recentes e devolve em ordem cronológica
        var recent = await Collection
            .Find(filter)
            .SortByDescending(m => m.CreatedAt)
            .Limit(limit)
            .ToListAsync();

        recent.Reverse();
        return recent;
    }
}
