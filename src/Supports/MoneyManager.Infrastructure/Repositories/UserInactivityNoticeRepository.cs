using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Interfaces;
using MoneyManager.Infrastructure.Data;

namespace MoneyManager.Infrastructure.Repositories;

/// <summary>
/// Controle dos avisos de ausência (especificação 014) e seleção dos candidatos. A seleção é uma
/// agregação a partir de <c>users</c> com <c>$lookup</c> em assinatura, presença, controle e
/// configurações, sem carregar os usuários em memória. As reservas são updates condicionais com
/// upsert: o índice único em <c>userId</c> faz a execução que perde a corrida receber chave
/// duplicada em vez de criar um segundo documento.
/// </summary>
public class UserInactivityNoticeRepository : Repository<UserInactivityNotice>, IUserInactivityNoticeRepository
{
    public const string CollectionName = "user_inactivity_notices";

    /// <summary>Valor de <c>noticeKind</c> na agregação para o aviso final.</summary>
    public const string FinalNoticeKind = "finalNotice";

    /// <summary>Valor de <c>noticeKind</c> na agregação para o lembrete.</summary>
    public const string ReminderKind = "reminder";

    private const string UsersCollectionName = "users";
    private const string SubscriptionsCollectionName = "subscriptions";

    private static readonly FilterDefinitionBuilder<UserInactivityNotice> F = Builders<UserInactivityNotice>.Filter;
    private static readonly UpdateDefinitionBuilder<UserInactivityNotice> U = Builders<UserInactivityNotice>.Update;

    private readonly IMongoCollection<BsonDocument> _users;

    public UserInactivityNoticeRepository(MongoContext context) : base(context, CollectionName)
    {
        _users = context.GetCollection<BsonDocument>(UsersCollectionName);
    }

    public async Task<InactivityNoticeCandidatePage> GetCandidatesAsync(InactivityNoticeCandidateQuery query)
    {
        var stages = BuildCandidateStages(query);
        var result = await _users
            .Aggregate<BsonDocument>(PipelineDefinition<BsonDocument, BsonDocument>.Create(stages))
            .FirstOrDefaultAsync();

        return result is null ? new InactivityNoticeCandidatePage() : MapCandidatePage(result);
    }

    public Task<bool> TryReserveReminderAsync(string userId, DateTime cycleAccessAtUtc, DateTime sentAtUtc)
        => TryReserveAsync(
            BuildReserveReminderFilter(userId, cycleAccessAtUtc),
            BuildReserveReminderUpdate(cycleAccessAtUtc, sentAtUtc));

    public Task<bool> TryReserveFinalNoticeAsync(
        string userId, DateTime cycleAccessAtUtc, DateTime sentAtUtc, DateTime deletionEligibleAtUtc)
        => TryReserveAsync(
            BuildReserveFinalNoticeFilter(userId, cycleAccessAtUtc),
            BuildReserveFinalNoticeUpdate(cycleAccessAtUtc, sentAtUtc, deletionEligibleAtUtc));

    public Task ReleaseReminderAsync(string userId, DateTime sentAtUtc)
        => Collection.UpdateOneAsync(
            F.Eq(n => n.UserId, userId) & F.Eq(n => n.ReminderSentAt, sentAtUtc),
            U.Unset(n => n.ReminderSentAt).Set(n => n.UpdatedAt, DateTime.UtcNow));

    public Task ReleaseFinalNoticeAsync(string userId, DateTime sentAtUtc)
        => Collection.UpdateOneAsync(
            F.Eq(n => n.UserId, userId) & F.Eq(n => n.FinalNoticeSentAt, sentAtUtc),
            U.Unset(n => n.FinalNoticeSentAt).Unset(n => n.DeletionEligibleAt).Set(n => n.UpdatedAt, DateTime.UtcNow));

    /// <summary>
    /// Documento do usuário que ainda aceita o lembrete na referência <paramref name="cycleAccessAtUtc"/>:
    /// sem ciclo, de um ciclo anterior ou do mesmo ciclo sem lembrete nem aviso final.
    /// </summary>
    public static FilterDefinition<UserInactivityNotice> BuildReserveReminderFilter(string userId, DateTime cycleAccessAtUtc)
        => F.Eq(n => n.UserId, userId)
            & F.Or(
                F.Lt(n => n.CycleAccessAt, cycleAccessAtUtc),
                F.Exists(n => n.CycleAccessAt, false),
                F.Eq(n => n.ReminderSentAt, null) & F.Eq(n => n.FinalNoticeSentAt, null));

    /// <summary>
    /// Reserva do lembrete: referência do ciclo e data do lembrete; as datas do aviso final só
    /// podem ser de um ciclo anterior (o filtro exige que não haja aviso no ciclo) e são apagadas.
    /// </summary>
    public static UpdateDefinition<UserInactivityNotice> BuildReserveReminderUpdate(DateTime cycleAccessAtUtc, DateTime sentAtUtc)
        => U.Set(n => n.CycleAccessAt, cycleAccessAtUtc)
            .Set(n => n.ReminderSentAt, sentAtUtc)
            .Unset(n => n.FinalNoticeSentAt)
            .Unset(n => n.DeletionEligibleAt)
            .Set(n => n.UpdatedAt, sentAtUtc)
            .SetOnInsert(n => n.CreatedAt, sentAtUtc);

    /// <summary>
    /// Documento do usuário que ainda aceita o aviso final na referência <paramref name="cycleAccessAtUtc"/>:
    /// sem ciclo, de um ciclo anterior ou do mesmo ciclo sem aviso final.
    /// </summary>
    public static FilterDefinition<UserInactivityNotice> BuildReserveFinalNoticeFilter(string userId, DateTime cycleAccessAtUtc)
        => F.Eq(n => n.UserId, userId)
            & F.Or(
                F.Lt(n => n.CycleAccessAt, cycleAccessAtUtc),
                F.Exists(n => n.CycleAccessAt, false),
                F.Eq(n => n.FinalNoticeSentAt, null));

    /// <summary>
    /// Reserva do aviso final, com pipeline de atualização: o lembrete gravado é mantido só se for
    /// do mesmo ciclo (referência gravada não anterior à atual); de um ciclo anterior, é removido.
    /// Dentro do mesmo <c>$set</c>, <c>$cycleAccessAt</c> tem o valor anterior à atualização, e um
    /// campo ausente é menor que qualquer data.
    /// </summary>
    public static BsonDocument BuildReserveFinalNoticeStage(DateTime cycleAccessAtUtc, DateTime sentAtUtc, DateTime deletionEligibleAtUtc)
    {
        var cycle = new BsonDateTime(cycleAccessAtUtc);
        var sentAt = new BsonDateTime(sentAtUtc);
        return new BsonDocument("$set", new BsonDocument
        {
            {
                "reminderSentAt", new BsonDocument("$cond", new BsonArray
                {
                    new BsonDocument("$lt", new BsonArray { "$cycleAccessAt", cycle }),
                    "$$REMOVE",
                    "$reminderSentAt",
                })
            },
            { "cycleAccessAt", cycle },
            { "finalNoticeSentAt", sentAt },
            { "deletionEligibleAt", new BsonDateTime(deletionEligibleAtUtc) },
            { "createdAt", new BsonDocument("$ifNull", new BsonArray { "$createdAt", sentAt }) },
            { "updatedAt", sentAt },
        });
    }

    private static UpdateDefinition<UserInactivityNotice> BuildReserveFinalNoticeUpdate(
        DateTime cycleAccessAtUtc, DateTime sentAtUtc, DateTime deletionEligibleAtUtc)
        => U.Pipeline(PipelineDefinition<UserInactivityNotice, UserInactivityNotice>.Create(
            new[] { BuildReserveFinalNoticeStage(cycleAccessAtUtc, sentAtUtc, deletionEligibleAtUtc) }));

    /// <summary>
    /// Agregação dos candidatos, a partir de <c>users</c>:
    /// <list type="number">
    /// <item>usuários não excluídos, com e-mail, só com nome, e-mail e o texto do <c>_id</c>;</item>
    /// <item>sem assinatura premium em vigor (<c>Premium</c> em <c>Trial</c>, <c>Active</c> ou <c>PastDue</c>);</item>
    /// <item>presença, controle e se os lembretes estão desativados;</item>
    /// <item>referência: último acesso da presença; sem presença, a referência do ciclo já
    /// registrado (para o ciclo não recomeçar se a presença mais antiga da base mudar) ou, sem
    /// ciclo, <see cref="InactivityNoticeCandidateQuery.FallbackReferenceUtc"/>; sem nenhuma, fica de fora;</item>
    /// <item>tipo devido pelas mesmas regras de <c>InactivityNoticePolicy</c>, com os limites da consulta;</item>
    /// <item><c>$facet</c> com os primeiros (avisos finais, depois a referência mais antiga) e o total.</item>
    /// </list>
    /// </summary>
    public static List<BsonDocument> BuildCandidateStages(InactivityNoticeCandidateQuery query)
    {
        var fallback = query.FallbackReferenceUtc is { } fallbackUtc
            ? (BsonValue)new BsonDateTime(fallbackUtc)
            : BsonNull.Value;

        var reminderSent = new BsonDocument("$and", new BsonArray { "$sameCycle", IsDate("$notice.reminderSentAt") });
        var finalSent = new BsonDocument("$and", new BsonArray { "$sameCycle", IsDate("$notice.finalNoticeSentAt") });

        // Aviso final: referência no limite, sem aviso no ciclo e, com lembrete no ciclo, lembrete
        // antigo o bastante; sem lembrete, só para quem desativou os lembretes
        var finalNoticeDue = new BsonDocument("$and", new BsonArray
        {
            Not("$finalSent"),
            new BsonDocument("$lte", new BsonArray { "$reference", query.FinalNoticeReferenceAtOrBeforeUtc }),
            new BsonDocument("$cond", new BsonArray
            {
                "$reminderSent",
                new BsonDocument("$lte", new BsonArray { "$notice.reminderSentAt", query.ReminderSentAtOrBeforeUtc }),
                "$remindersDisabled",
            }),
        });

        // Lembrete: referência no limite, nada enviado no ciclo e lembretes ativos
        var reminderDue = new BsonDocument("$and", new BsonArray
        {
            Not("$finalSent"),
            Not("$reminderSent"),
            Not("$remindersDisabled"),
            new BsonDocument("$lte", new BsonArray { "$reference", query.ReminderReferenceAtOrBeforeUtc }),
        });

        return
        [
            new BsonDocument("$match", new BsonDocument
            {
                { "isDeleted", new BsonDocument("$ne", true) },
                { "email", new BsonDocument { { "$type", "string" }, { "$ne", "" } } },
            }),
            new BsonDocument("$project", new BsonDocument
            {
                { "name", 1 },
                { "email", 1 },
                { "userIdText", new BsonDocument("$toString", "$_id") },
            }),
            new BsonDocument("$lookup", new BsonDocument
            {
                { "from", SubscriptionsCollectionName },
                { "let", new BsonDocument("userId", "$userIdText") },
                {
                    "pipeline", new BsonArray
                    {
                        new BsonDocument("$match", new BsonDocument("$expr", new BsonDocument("$eq", new BsonArray { "$userId", "$$userId" }))),
                        new BsonDocument("$match", BuildPremiumInForceMatch()),
                        new BsonDocument("$limit", 1),
                        new BsonDocument("$project", new BsonDocument("_id", 1)),
                    }
                },
                { "as", "premiumInForce" },
            }),
            new BsonDocument("$match", new BsonDocument("premiumInForce", new BsonDocument("$size", 0))),
            Lookup(UserPresenceRepository.CollectionName, "presences"),
            Lookup(CollectionName, "notices"),
            new BsonDocument("$lookup", new BsonDocument
            {
                { "from", UserSettingsRepository.CollectionName },
                { "let", new BsonDocument("userId", "$userIdText") },
                {
                    "pipeline", new BsonArray
                    {
                        new BsonDocument("$match", new BsonDocument("$expr", new BsonDocument("$eq", new BsonArray { "$userId", "$$userId" }))),
                        new BsonDocument("$match", new BsonDocument("inactivityRemindersDisabledAt", new BsonDocument("$type", "date"))),
                        new BsonDocument("$limit", 1),
                        new BsonDocument("$project", new BsonDocument("_id", 1)),
                    }
                },
                { "as", "remindersDisabledSettings" },
            }),
            new BsonDocument("$set", new BsonDocument
            {
                { "presence", new BsonDocument("$arrayElemAt", new BsonArray { "$presences", 0 }) },
                { "notice", new BsonDocument("$arrayElemAt", new BsonArray { "$notices", 0 }) },
                { "remindersDisabled", new BsonDocument("$gt", new BsonArray { new BsonDocument("$size", "$remindersDisabledSettings"), 0 }) },
            }),
            new BsonDocument("$set", new BsonDocument("reference", new BsonDocument("$ifNull", new BsonArray
            {
                "$presence.lastAccessAt",
                new BsonDocument("$ifNull", new BsonArray { "$notice.cycleAccessAt", fallback }),
            }))),
            new BsonDocument("$match", new BsonDocument("reference", new BsonDocument("$type", "date"))),
            new BsonDocument("$set", new BsonDocument("sameCycle", new BsonDocument("$and", new BsonArray
            {
                IsDate("$notice.cycleAccessAt"),
                new BsonDocument("$lte", new BsonArray { "$reference", "$notice.cycleAccessAt" }),
            }))),
            new BsonDocument("$set", new BsonDocument
            {
                { "reminderSent", reminderSent },
                { "finalSent", finalSent },
            }),
            new BsonDocument("$set", new BsonDocument("noticeKind", new BsonDocument("$switch", new BsonDocument
            {
                {
                    "branches", new BsonArray
                    {
                        new BsonDocument { { "case", finalNoticeDue }, { "then", FinalNoticeKind } },
                        new BsonDocument { { "case", reminderDue }, { "then", ReminderKind } },
                    }
                },
                { "default", BsonNull.Value },
            }))),
            new BsonDocument("$match", new BsonDocument("noticeKind", new BsonDocument("$ne", BsonNull.Value))),
            BuildCandidateFacetStage(query.Limit),
        ];
    }

    /// <summary>
    /// Assinatura premium em vigor, como gravada (enums como número): plano <c>Premium</c> em
    /// <c>Trial</c>, <c>Active</c> ou <c>PastDue</c>, não excluída. <c>Expired</c> e <c>Cancelled</c>
    /// não contam.
    /// </summary>
    public static BsonDocument BuildPremiumInForceMatch()
        => new()
        {
            { "isDeleted", new BsonDocument("$ne", true) },
            { "plan", (int)PlanType.Premium },
            {
                "status", new BsonDocument("$in", new BsonArray
                {
                    (int)SubscriptionStatus.Trial,
                    (int)SubscriptionStatus.Active,
                    (int)SubscriptionStatus.PastDue,
                })
            },
        };

    /// <summary>
    /// <c>$facet</c> com os primeiros candidatos (avisos finais primeiro, depois a referência mais
    /// antiga, com o <c>_id</c> para desempate estável) e o total devido.
    /// </summary>
    public static BsonDocument BuildCandidateFacetStage(int limit)
    {
        var items = new BsonArray
        {
            new BsonDocument("$set", new BsonDocument("noticePriority", new BsonDocument("$cond", new BsonArray
            {
                new BsonDocument("$eq", new BsonArray { "$noticeKind", FinalNoticeKind }),
                0,
                1,
            }))),
            new BsonDocument("$sort", new BsonDocument
            {
                { "noticePriority", 1 },
                { "reference", 1 },
                { "_id", 1 },
            }),
            new BsonDocument("$limit", limit),
            new BsonDocument("$project", new BsonDocument
            {
                { "name", 1 },
                { "email", 1 },
                { "reference", 1 },
                { "remindersDisabled", 1 },
                { "notice", 1 },
            }),
        };

        return new BsonDocument("$facet", new BsonDocument
        {
            { "items", items },
            { "total", new BsonArray { new BsonDocument("$count", "count") } },
        });
    }

    private static InactivityNoticeCandidatePage MapCandidatePage(BsonDocument result)
    {
        var items = result["items"].AsBsonArray.Select(value =>
        {
            var document = value.AsBsonDocument;
            return new InactivityNoticeCandidate
            {
                UserId = document["_id"].ToString()!,
                Name = StringOrNull(document, "name") ?? string.Empty,
                Email = StringOrNull(document, "email") ?? string.Empty,
                ReferenceUtc = document["reference"].ToUniversalTime(),
                RemindersDisabled = document.TryGetValue("remindersDisabled", out var disabled) && disabled.IsBoolean && disabled.AsBoolean,
                Notice = document.TryGetValue("notice", out var notice) && notice.IsBsonDocument
                    ? BsonSerializer.Deserialize<UserInactivityNotice>(notice.AsBsonDocument)
                    : null,
            };
        }).ToList();

        var total = result["total"].AsBsonArray.FirstOrDefault()?.AsBsonDocument["count"].ToInt64() ?? 0;
        return new InactivityNoticeCandidatePage { Items = items, TotalDue = total };
    }

    private async Task<bool> TryReserveAsync(
        FilterDefinition<UserInactivityNotice> filter, UpdateDefinition<UserInactivityNotice> update)
    {
        try
        {
            var result = await Collection.UpdateOneAsync(filter, update, new UpdateOptions { IsUpsert = true });
            return result.MatchedCount > 0 || result.UpsertedId is not null;
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            // O documento existe e já tem o envio deste ciclo: o filtro não casou e o upsert
            // esbarrou no índice único em userId
            return false;
        }
    }

    private static BsonDocument Lookup(string from, string @as)
        => new("$lookup", new BsonDocument
        {
            { "from", from },
            { "localField", "userIdText" },
            { "foreignField", "userId" },
            { "as", @as },
        });

    private static BsonDocument IsDate(string field)
        => new("$eq", new BsonArray { new BsonDocument("$type", field), "date" });

    private static BsonDocument Not(string field) => new("$not", new BsonArray { field });

    private static string? StringOrNull(BsonDocument document, string field)
        => document.TryGetValue(field, out var value) && value.IsString ? value.AsString : null;
}
