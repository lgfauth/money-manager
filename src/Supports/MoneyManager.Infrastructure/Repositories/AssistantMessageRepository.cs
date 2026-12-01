using MongoDB.Bson;
using MongoDB.Driver;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Exceptions;
using MoneyManager.Domain.Interfaces;
using MoneyManager.Infrastructure.Data;

namespace MoneyManager.Infrastructure.Repositories;

public class AssistantMessageRepository : Repository<AssistantMessage>, IAssistantMessageRepository
{
    public const string CollectionName = "assistant_messages";

    public AssistantMessageRepository(MongoContext context) : base(context, CollectionName) { }

    public override async Task<AssistantMessage> AddAsync(AssistantMessage entity)
    {
        try
        {
            return await base.AddAsync(entity);
        }
        catch (MongoWriteException ex) when (IsProcessingConflict(ex.WriteError?.Category, ex.WriteError?.Message))
        {
            // Segunda pergunta simultânea do mesmo usuário: o índice único parcial recusou a inserção
            throw new AssistantQuestionInProgressException();
        }
    }

    /// <summary>
    /// Verdadeiro quando o erro de escrita é a chave duplicada do índice de "uma pergunta por vez"
    /// (<see cref="MongoContext.AssistantProcessingIndexName"/>), e não de outro índice.
    /// </summary>
    public static bool IsProcessingConflict(ServerErrorCategory? category, string? message)
        => category == ServerErrorCategory.DuplicateKey
           && message is not null
           && message.Contains(MongoContext.AssistantProcessingIndexName, StringComparison.Ordinal);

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

    public async Task<long> CountUserQuestionsAsync(
        string userId,
        DateTime fromUtc,
        DateTime toUtc,
        IReadOnlyCollection<AssistantMessageStatus> statuses)
    {
        // Usa o índice userId + createdAt; sem filtro de isDeleted, para excluir conversa não devolver cota
        var filter = Builders<AssistantMessage>.Filter.And(
            Builders<AssistantMessage>.Filter.Eq(m => m.UserId, userId),
            Builders<AssistantMessage>.Filter.Gte(m => m.CreatedAt, fromUtc),
            Builders<AssistantMessage>.Filter.Lt(m => m.CreatedAt, toUtc),
            Builders<AssistantMessage>.Filter.Eq(m => m.Role, AssistantMessageRole.User),
            Builders<AssistantMessage>.Filter.In(m => m.Status, statuses));

        return await Collection.CountDocumentsAsync(filter);
    }

    public async Task<decimal> SumCostUsdAsync(DateTime fromUtc, DateTime toUtc)
    {
        var filter = Builders<AssistantMessage>.Filter.And(
            Builders<AssistantMessage>.Filter.Gte(m => m.CreatedAt, fromUtc),
            Builders<AssistantMessage>.Filter.Lt(m => m.CreatedAt, toUtc));

        // costUsd é Decimal128: o $sum é feito no banco, sem perda de precisão; nulos são ignorados
        var result = await Collection.Aggregate()
            .Match(filter)
            .Group(new BsonDocument
            {
                { "_id", BsonNull.Value },
                { "total", new BsonDocument("$sum", "$costUsd") }
            })
            .FirstOrDefaultAsync();

        return result is null ? 0m : result["total"].ToDecimal();
    }

    public async Task<long> ReleaseStaleQuestionsAsync(string userId, DateTime startedBeforeUtc, string errorCode, DateTime nowUtc)
    {
        var filter = Builders<AssistantMessage>.Filter.And(
            Builders<AssistantMessage>.Filter.Eq(m => m.UserId, userId),
            Builders<AssistantMessage>.Filter.Eq(m => m.Role, AssistantMessageRole.User),
            Builders<AssistantMessage>.Filter.Eq(m => m.Status, AssistantMessageStatus.Processing),
            Builders<AssistantMessage>.Filter.Lt(m => m.CreatedAt, startedBeforeUtc));

        var update = Builders<AssistantMessage>.Update
            .Set(m => m.Status, AssistantMessageStatus.Error)
            .Set(m => m.ErrorCode, errorCode)
            .Set(m => m.UpdatedAt, nowUtc);

        var result = await Collection.UpdateManyAsync(filter, update);
        return result.ModifiedCount;
    }

    public async Task SetFeedbackAsync(string messageId, string userId, AssistantFeedback feedback)
    {
        await Collection.UpdateOneAsync(
            Builders<AssistantMessage>.Filter.Eq(m => m.Id, messageId) & Builders<AssistantMessage>.Filter.Eq(m => m.UserId, userId),
            Builders<AssistantMessage>.Update
                .Set(m => m.Feedback, feedback)
                .Set(m => m.UpdatedAt, feedback.UpdatedAt));
    }
}
