using MongoDB.Bson;
using MongoDB.Driver;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Interfaces;
using MoneyManager.Infrastructure.Data;

namespace MoneyManager.Infrastructure.Repositories;

/// <summary>
/// Fila de e-mails. Toda mudança de situação é uma atualização condicional no próprio MongoDB
/// (filtro pela situação esperada), então dois workers nunca enviam o mesmo item.
/// </summary>
public class EmailOutboxRepository : Repository<EmailOutboxItem>, IEmailOutboxRepository
{
    public const string CollectionName = "email_outbox";

    private static readonly FilterDefinitionBuilder<EmailOutboxItem> F = Builders<EmailOutboxItem>.Filter;
    private static readonly UpdateDefinitionBuilder<EmailOutboxItem> U = Builders<EmailOutboxItem>.Update;

    public EmailOutboxRepository(MongoContext context) : base(context, CollectionName)
    {
    }

    public async Task<EmailOutboxItem?> ClaimNextDueAsync(DateTime nowUtc)
    {
        var options = new FindOneAndUpdateOptions<EmailOutboxItem>
        {
            Sort = BuildClaimSort(),
            ReturnDocument = ReturnDocument.After,
        };

        return await Collection.FindOneAndUpdateAsync(BuildDueFilter(nowUtc), BuildClaimUpdate(nowUtc), options);
    }

    public Task<bool> AnyDueAsync(DateTime nowUtc)
        => Collection.Find(BuildDueFilter(nowUtc)).Limit(1).AnyAsync();

    public Task<bool> AnyStuckAsync(DateTime startedBeforeUtc)
        => Collection.Find(BuildStuckFilter(startedBeforeUtc)).Limit(1).AnyAsync();

    public Task MarkSentAsync(string id, DateTime sentAtUtc)
        => Collection.UpdateOneAsync(BuildSendingFilter(id), BuildSentUpdate(sentAtUtc));

    public Task ScheduleRetryAsync(string id, DateTime nextAttemptAtUtc, string reason, DateTime nowUtc)
        => Collection.UpdateOneAsync(BuildSendingFilter(id), BuildRetryUpdate(nextAttemptAtUtc, reason, nowUtc));

    public Task MarkFailedAsync(string id, string reason, DateTime nowUtc)
        => Collection.UpdateOneAsync(BuildSendingFilter(id), BuildFailedUpdate(reason, nowUtc));

    public Task ReturnToQueueAsync(string id, DateTime nowUtc)
        => Collection.UpdateOneAsync(BuildSendingFilter(id), BuildReturnToQueueUpdate(nowUtc));

    public async Task<EmailOutboxStuckRelease> ReleaseStuckAsync(DateTime startedBeforeUtc, int maxAttempts, string failureReason, DateTime nowUtc)
    {
        // Primeiro os que esgotaram as tentativas; o restante volta para a fila
        var failed = await Collection.UpdateManyAsync(
            BuildStuckFilter(startedBeforeUtc) & F.Gte(i => i.Attempts, maxAttempts),
            BuildFailedUpdate(failureReason, nowUtc));

        var requeued = await Collection.UpdateManyAsync(
            BuildStuckFilter(startedBeforeUtc),
            BuildRetryUpdate(nowUtc, "Envio interrompido (item preso)", nowUtc));

        return new EmailOutboxStuckRelease(requeued.ModifiedCount, failed.ModifiedCount);
    }

    public Task<long> CountByUserAndTypeSinceAsync(string userId, EmailType type, DateTime sinceUtc)
        => Collection.CountDocumentsAsync(BuildUserTypeSinceFilter(userId, type, sinceUtc));

    public async Task<IReadOnlyList<DateTime>> GetCreatedAtByUserAndTypeSinceAsync(string userId, EmailType type, DateTime sinceUtc)
        => await Collection.Find(BuildUserTypeSinceFilter(userId, type, sinceUtc))
            .Sort(Builders<EmailOutboxItem>.Sort.Descending(i => i.CreatedAt))
            .Project(i => i.CreatedAt)
            .ToListAsync();

    /// <summary>Itens pendentes com a próxima tentativa já vencida.</summary>
    public static FilterDefinition<EmailOutboxItem> BuildDueFilter(DateTime nowUtc)
        => F.Eq(i => i.Status, EmailOutboxStatus.Pending) & F.Lte(i => i.NextAttemptAt, nowUtc);

    /// <summary>Mais antigo primeiro, pela próxima tentativa e depois pela criação.</summary>
    public static SortDefinition<EmailOutboxItem> BuildClaimSort()
        => Builders<EmailOutboxItem>.Sort.Ascending(i => i.NextAttemptAt).Ascending(i => i.CreatedAt);

    /// <summary>Reserva: passa a Sending, soma a tentativa e marca o início do envio.</summary>
    public static UpdateDefinition<EmailOutboxItem> BuildClaimUpdate(DateTime nowUtc)
        => U.Set(i => i.Status, EmailOutboxStatus.Sending)
            .Set(i => i.SendingStartedAt, nowUtc)
            .Set(i => i.UpdatedAt, nowUtc)
            .Inc(i => i.Attempts, 1);

    /// <summary>O item, só enquanto estiver em Sending (quem reservou é quem conclui).</summary>
    public static FilterDefinition<EmailOutboxItem> BuildSendingFilter(string id)
        => F.Eq(i => i.Id, id) & F.Eq(i => i.Status, EmailOutboxStatus.Sending);

    /// <summary>Itens em Sending iniciados antes do limite (Worker derrubado no meio do envio).</summary>
    public static FilterDefinition<EmailOutboxItem> BuildStuckFilter(DateTime startedBeforeUtc)
        => F.Eq(i => i.Status, EmailOutboxStatus.Sending) & F.Lt(i => i.SendingStartedAt, startedBeforeUtc);

    /// <summary>
    /// Enviado: registra a data, limpa o erro e apaga os placeholders e os cabeçalhos (link com
    /// token). Item sem dono (<c>userId</c> ausente, nulo ou vazio) também perde o endereço. É um
    /// pipeline de atualização, para decidir sobre o endereço no mesmo update.
    /// </summary>
    public static UpdateDefinition<EmailOutboxItem> BuildSentUpdate(DateTime sentAtUtc)
        => Pipeline(
            new BsonDocument
            {
                { "status", EmailOutboxStatus.Sent.ToString() },
                { "sentAt", new BsonDateTime(sentAtUtc) },
                { "updatedAt", new BsonDateTime(sentAtUtc) },
                { "toEmail", BuildKeepRecipientOnlyWithOwnerExpression() },
            },
            "placeholders", "headers", "sendingStartedAt", "failureReason");

    /// <summary>Nova tentativa: volta a Pending com a próxima data e o motivo do erro.</summary>
    public static UpdateDefinition<EmailOutboxItem> BuildRetryUpdate(DateTime nextAttemptAtUtc, string reason, DateTime nowUtc)
        => U.Set(i => i.Status, EmailOutboxStatus.Pending)
            .Set(i => i.NextAttemptAt, nextAttemptAtUtc)
            .Set(i => i.FailureReason, reason)
            .Set(i => i.UpdatedAt, nowUtc)
            .Unset(i => i.SendingStartedAt);

    /// <summary>
    /// Falha definitiva: guarda o motivo e apaga os placeholders e os cabeçalhos; item sem dono
    /// também perde o endereço. Usado também na liberação de itens presos que esgotaram as tentativas.
    /// </summary>
    public static UpdateDefinition<EmailOutboxItem> BuildFailedUpdate(string reason, DateTime nowUtc)
        => Pipeline(
            new BsonDocument
            {
                { "status", EmailOutboxStatus.Failed.ToString() },
                // $literal: o motivo é texto, nunca uma referência a campo
                { "failureReason", new BsonDocument("$literal", reason) },
                { "updatedAt", new BsonDateTime(nowUtc) },
                { "toEmail", BuildKeepRecipientOnlyWithOwnerExpression() },
            },
            "placeholders", "headers", "sendingStartedAt");

    /// <summary>
    /// Expressão do endereço ao encerrar o item: mantido quando há <c>userId</c> em texto não vazio
    /// (o item é apagado com a conta); removido do documento quando não há.
    /// </summary>
    public static BsonDocument BuildKeepRecipientOnlyWithOwnerExpression()
        => new("$cond", new BsonArray
        {
            new BsonDocument("$and", new BsonArray
            {
                new BsonDocument("$eq", new BsonArray { new BsonDocument("$type", "$userId"), "string" }),
                new BsonDocument("$ne", new BsonArray { "$userId", "" }),
            }),
            "$toEmail",
            "$$REMOVE",
        });

    // Pipeline de atualização com um $set e um $unset
    private static UpdateDefinition<EmailOutboxItem> Pipeline(BsonDocument set, params string[] unset)
        => U.Pipeline(PipelineDefinition<EmailOutboxItem, EmailOutboxItem>.Create(new[]
        {
            new BsonDocument("$set", set),
            new BsonDocument("$unset", new BsonArray(unset)),
        }));

    /// <summary>Devolução sem envio: volta a Pending já vencido e desconta a tentativa da reserva.</summary>
    public static UpdateDefinition<EmailOutboxItem> BuildReturnToQueueUpdate(DateTime nowUtc)
        => U.Set(i => i.Status, EmailOutboxStatus.Pending)
            .Set(i => i.NextAttemptAt, nowUtc)
            .Set(i => i.UpdatedAt, nowUtc)
            .Unset(i => i.SendingStartedAt)
            .Inc(i => i.Attempts, -1);

    /// <summary>E-mails do tipo criados para o usuário desde a data (base dos limites de reenvio).</summary>
    public static FilterDefinition<EmailOutboxItem> BuildUserTypeSinceFilter(string userId, EmailType type, DateTime sinceUtc)
        => F.Eq(i => i.UserId, userId) & F.Eq(i => i.Type, type) & F.Gte(i => i.CreatedAt, sinceUtc);
}
