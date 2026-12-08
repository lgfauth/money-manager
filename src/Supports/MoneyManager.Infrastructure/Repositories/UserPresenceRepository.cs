using System.Text.RegularExpressions;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Interfaces;
using MoneyManager.Infrastructure.Data;

namespace MoneyManager.Infrastructure.Repositories;

/// <summary>
/// Presença dos usuários. Login e renovação gravam por upsert com pipeline de atualização:
/// o próprio MongoDB lê os valores atuais e incrementa os contadores, sem que a aplicação leia e
/// regrave o documento, então acessos simultâneos não perdem contagem. O índice único em
/// <c>userId</c> garante um documento por usuário.
/// </summary>
public class UserPresenceRepository : Repository<UserPresence>, IUserPresenceRepository
{
    public const string CollectionName = "user_presences";

    private const string UsersCollectionName = "users";

    private readonly IMongoCollection<BsonDocument> _users;

    public UserPresenceRepository(MongoContext context) : base(context, CollectionName)
    {
        _users = context.GetCollection<BsonDocument>(UsersCollectionName);
    }

    public Task RecordLoginAsync(string userId, DateTime accessedAtUtc, string activeDay, UserPlatform platform)
        => UpsertAsync(userId, BuildLoginStage(accessedAtUtc, activeDay, platform));

    public Task RecordSessionRefreshAsync(string userId, DateTime accessedAtUtc, string activeDay, UserPlatform platform)
        => UpsertAsync(userId, BuildSessionRefreshStage(accessedAtUtc, activeDay, platform));

    /// <summary>Filtro do documento de presença do usuário.</summary>
    public static FilterDefinition<UserPresence> BuildUserFilter(string userId)
        => Builders<UserPresence>.Filter.Eq(p => p.UserId, userId);

    /// <summary>
    /// Estágio <c>$set</c> do login: conta o login, atualiza último login e último acesso e, na
    /// primeira vez, preenche primeiro login e criação. Dentro do mesmo <c>$set</c>, os campos
    /// citados com <c>$</c> têm o valor anterior à atualização.
    /// </summary>
    public static BsonDocument BuildLoginStage(DateTime accessedAtUtc, string activeDay, UserPlatform platform)
    {
        var now = new BsonDateTime(accessedAtUtc);
        return new BsonDocument("$set", new BsonDocument
        {
            { "firstLoginAt", IfNull("$firstLoginAt", now) },
            { "lastLoginAt", now },
            { "lastAccessAt", now },
            { "loginCount", new BsonDocument("$add", new BsonArray { IfNull("$loginCount", 0), 1 }) },
            { "activeDaysCount", ActiveDaysCountExpression(activeDay) },
            { "lastActiveDay", Literal(activeDay) },
            { "lastPlatform", Literal(platform.ToString()) },
            { "createdAt", IfNull("$createdAt", now) },
            { "updatedAt", now },
        });
    }

    /// <summary>
    /// Estágio <c>$set</c> da renovação de sessão: atualiza último acesso, dia ativo e plataforma,
    /// sem tocar no contador nem nas datas de login. Sem documento prévio, cria-o com
    /// <c>loginCount = 0</c> e sem primeiro login.
    /// </summary>
    public static BsonDocument BuildSessionRefreshStage(DateTime accessedAtUtc, string activeDay, UserPlatform platform)
    {
        var now = new BsonDateTime(accessedAtUtc);
        return new BsonDocument("$set", new BsonDocument
        {
            { "lastAccessAt", now },
            { "loginCount", IfNull("$loginCount", 0) },
            { "activeDaysCount", ActiveDaysCountExpression(activeDay) },
            { "lastActiveDay", Literal(activeDay) },
            { "lastPlatform", Literal(platform.ToString()) },
            { "createdAt", IfNull("$createdAt", now) },
            { "updatedAt", now },
        });
    }

    public async Task<UserActivityAdminPage> GetUserActivityForAdminAsync(
        UserActivityAdminFilter filter, UserActivitySummaryLimits summaryLimits, int skip, int limit)
    {
        var stages = BuildUserActivityBaseStages(filter.Search);
        stages.Add(BuildUserActivityFacetStage(filter, summaryLimits, skip, limit));

        var result = await _users
            .Aggregate<BsonDocument>(PipelineDefinition<BsonDocument, BsonDocument>.Create(stages))
            .FirstOrDefaultAsync();

        return result is null ? new UserActivityAdminPage() : MapUserActivityPage(result);
    }

    public async Task<DateTime?> GetOldestPresenceCreatedAtAsync()
    {
        var oldest = await Collection
            .Find(Builders<UserPresence>.Filter.Empty)
            .SortBy(p => p.CreatedAt)
            .Limit(1)
            .FirstOrDefaultAsync();
        return oldest?.CreatedAt;
    }

    /// <summary>
    /// Estágios comuns da listagem de uso, a partir de <c>users</c>: usuários não excluídos (e a
    /// busca, se houver), só os campos exibidos (nunca senha, tokens ou chaves), a presença pelo
    /// texto do <c>_id</c> e o indicador <c>withoutPresence</c>. Também traz os avisos de ausência
    /// (especificação 014): <c>reminderSentAt</c>, <c>finalNoticeSentAt</c> e
    /// <c>deletionEligibleAt</c> só quando são do ciclo atual (a referência atual, o último acesso
    /// ou, sem presença, a do próprio ciclo, não é posterior a <c>cycleAccessAt</c>, como em
    /// <see cref="UserInactivityNotice.IsSameCycle"/>), e <c>inactivityRemindersDisabledAt</c> das
    /// configurações. Para a exclusão de contas inativas (especificação 015), sinaliza em
    /// <c>noticeFromPreviousCycle</c> quando há lembrete ou aviso final de um ciclo anterior (a
    /// pessoa voltou a acessar depois dele), sem devolver as datas antigas.
    /// </summary>
    public static List<BsonDocument> BuildUserActivityBaseStages(string? search)
    {
        var match = new BsonDocument("isDeleted", new BsonDocument("$ne", true));
        if (!string.IsNullOrWhiteSpace(search))
        {
            // Texto literal: caracteres de expressão regular são escapados
            var pattern = new BsonRegularExpression(Regex.Escape(search.Trim()), "i");
            match.Add("$or", new BsonArray
            {
                new BsonDocument("name", pattern),
                new BsonDocument("fullName", pattern),
                new BsonDocument("email", pattern),
            });
        }

        return
        [
            new BsonDocument("$match", match),
            new BsonDocument("$project", new BsonDocument
            {
                { "name", 1 },
                { "fullName", 1 },
                { "email", 1 },
                { "createdAt", 1 },
                { "userIdText", new BsonDocument("$toString", "$_id") },
            }),
            new BsonDocument("$lookup", new BsonDocument
            {
                { "from", CollectionName },
                { "localField", "userIdText" },
                { "foreignField", "userId" },
                { "as", "presences" },
            }),
            LookupByUserId(UserInactivityNoticeRepository.CollectionName, "notices",
                new BsonDocument
                {
                    { "_id", 0 },
                    { "cycleAccessAt", 1 },
                    { "reminderSentAt", 1 },
                    { "finalNoticeSentAt", 1 },
                    { "deletionEligibleAt", 1 },
                }),
            LookupByUserId(UserSettingsRepository.CollectionName, "settings",
                new BsonDocument
                {
                    { "_id", 0 },
                    { "inactivityRemindersDisabledAt", 1 },
                }),
            new BsonDocument("$set", new BsonDocument
            {
                { "presence", new BsonDocument("$arrayElemAt", new BsonArray { "$presences", 0 }) },
                { "withoutPresence", new BsonDocument("$eq", new BsonArray { new BsonDocument("$size", "$presences"), 0 }) },
                { "notice", new BsonDocument("$arrayElemAt", new BsonArray { "$notices", 0 }) },
                { "inactivityRemindersDisabledAt", new BsonDocument("$arrayElemAt", new BsonArray { "$settings.inactivityRemindersDisabledAt", 0 }) },
            }),
            new BsonDocument("$set", new BsonDocument("noticeInCurrentCycle", new BsonDocument("$and", new BsonArray
            {
                new BsonDocument("$eq", new BsonArray { new BsonDocument("$type", "$notice.cycleAccessAt"), "date" }),
                new BsonDocument("$lte", new BsonArray
                {
                    new BsonDocument("$ifNull", new BsonArray { "$presence.lastAccessAt", "$notice.cycleAccessAt" }),
                    "$notice.cycleAccessAt",
                }),
            }))),
            new BsonDocument("$set", new BsonDocument
            {
                { "reminderSentAt", CurrentCycleField("reminderSentAt") },
                { "finalNoticeSentAt", CurrentCycleField("finalNoticeSentAt") },
                { "deletionEligibleAt", CurrentCycleField("deletionEligibleAt") },
                {
                    "noticeFromPreviousCycle", new BsonDocument("$and", new BsonArray
                    {
                        IsDateField("$notice.cycleAccessAt"),
                        new BsonDocument("$not", new BsonArray { "$noticeInCurrentCycle" }),
                        new BsonDocument("$or", new BsonArray
                        {
                            IsDateField("$notice.reminderSentAt"),
                            IsDateField("$notice.finalNoticeSentAt"),
                        }),
                    })
                },
            }),
            new BsonDocument("$unset", new BsonArray { "presences", "userIdText", "notices", "settings", "notice", "noticeInCurrentCycle" }),
        ];
    }

    // Um documento da coleção do usuário (pelo texto do _id), só com os campos projetados
    private static BsonDocument LookupByUserId(string collection, string asField, BsonDocument projection)
        => new("$lookup", new BsonDocument
        {
            { "from", collection },
            { "let", new BsonDocument("userId", "$userIdText") },
            {
                "pipeline", new BsonArray
                {
                    new BsonDocument("$match", new BsonDocument("$expr", new BsonDocument("$eq", new BsonArray { "$userId", "$$userId" }))),
                    new BsonDocument("$limit", 1),
                    new BsonDocument("$project", projection),
                }
            },
            { "as", asField },
        });

    // Se o campo existe e é uma data (campo ausente tem tipo "missing")
    private static BsonDocument IsDateField(string field)
        => new("$eq", new BsonArray { new BsonDocument("$type", field), "date" });

    // Campo do controle de avisos só quando ele é do ciclo atual; senão o campo não existe
    private static BsonDocument CurrentCycleField(string field)
        => new("$cond", new BsonArray { "$noticeInCurrentCycle", $"$notice.{field}", "$$REMOVE" });

    /// <summary>
    /// Estágio <c>$facet</c> com a página (faixa, ordenação, salto e limite), o total da faixa e o
    /// resumo (sem a faixa). Ordem: quem está há mais tempo sem acesso primeiro; os sem presença no
    /// fim, do cadastro mais antigo para o mais recente.
    /// </summary>
    public static BsonDocument BuildUserActivityFacetStage(
        UserActivityAdminFilter filter, UserActivitySummaryLimits summaryLimits, int skip, int limit)
    {
        var rangeMatch = BuildUserActivityRangeMatch(filter);
        var items = new BsonArray();
        var total = new BsonArray();
        if (rangeMatch.ElementCount > 0)
        {
            items.Add(new BsonDocument("$match", rangeMatch));
            total.Add(new BsonDocument("$match", rangeMatch));
        }

        // Aviso final enviado: quem pode ser excluído primeiro vem antes
        items.Add(new BsonDocument("$sort", filter.OnlyFinalNoticeSent
            ? new BsonDocument
            {
                { "deletionEligibleAt", 1 },
                { "_id", 1 },
            }
            : new BsonDocument
            {
                { "withoutPresence", 1 },
                { "presence.lastAccessAt", 1 },
                { "createdAt", 1 },
                { "_id", 1 },
            }));
        items.Add(new BsonDocument("$skip", skip));
        items.Add(new BsonDocument("$limit", limit));
        // Pedido de exclusão mais recente (especificação 015), só para os itens da página
        items.AddRange(BuildLatestDeletionRequestStages());
        total.Add(new BsonDocument("$count", "count"));

        var hasPresence = new BsonDocument("$not", new BsonArray { "$withoutPresence" });
        var summary = new BsonArray
        {
            new BsonDocument("$group", new BsonDocument
            {
                { "_id", BsonNull.Value },
                { "total", new BsonDocument("$sum", 1) },
                { "last7Days", CountWhen(hasPresence, new BsonDocument("$gte", new BsonArray { "$presence.lastAccessAt", summaryLimits.Last7DaysFromUtc })) },
                { "last30Days", CountWhen(hasPresence, new BsonDocument("$gte", new BsonArray { "$presence.lastAccessAt", summaryLimits.Last30DaysFromUtc })) },
                { "over45Days", CountWhen(hasPresence, new BsonDocument("$lt", new BsonArray { "$presence.lastAccessAt", summaryLimits.Over45DaysBeforeUtc })) },
                { "over60Days", CountWhen(hasPresence, new BsonDocument("$lt", new BsonArray { "$presence.lastAccessAt", summaryLimits.Over60DaysBeforeUtc })) },
                { "withoutPresence", CountWhen("$withoutPresence") },
            }),
        };

        return new BsonDocument("$facet", new BsonDocument
        {
            { "items", items },
            { "total", total },
            { "summary", summary },
        });
    }

    /// <summary>
    /// Pedido de exclusão por inatividade mais recente do usuário, em <c>deletionRequest</c>: só
    /// situação, datas, código do cancelamento e tipo do erro (nunca o motivo nem o admin). Fica
    /// depois do <c>$limit</c> da página, para não consultar os pedidos de todos os usuários.
    /// </summary>
    public static IReadOnlyList<BsonDocument> BuildLatestDeletionRequestStages() =>
    [
        new BsonDocument("$lookup", new BsonDocument
        {
            { "from", InactiveAccountDeletionRequestRepository.CollectionName },
            { "let", new BsonDocument("userId", new BsonDocument("$toString", "$_id")) },
            {
                "pipeline", new BsonArray
                {
                    new BsonDocument("$match", new BsonDocument("$expr", new BsonDocument("$eq", new BsonArray { "$userId", "$$userId" }))),
                    new BsonDocument("$sort", new BsonDocument("requestedAt", -1)),
                    new BsonDocument("$limit", 1),
                    new BsonDocument("$project", new BsonDocument
                    {
                        { "_id", 0 },
                        { "status", 1 },
                        { "requestedAt", 1 },
                        { "finishedAt", 1 },
                        { "cancelReason", 1 },
                        { "errorType", 1 },
                    }),
                }
            },
            { "as", "deletionRequests" },
        }),
        new BsonDocument("$set", new BsonDocument(
            "deletionRequest", new BsonDocument("$arrayElemAt", new BsonArray { "$deletionRequests", 0 }))),
        new BsonDocument("$unset", "deletionRequests"),
    ];

    /// <summary>
    /// Filtro da faixa sobre os documentos já com <c>presence</c> e <c>withoutPresence</c>. Os
    /// limites de data só casam com quem tem presença, porque campo ausente não satisfaz
    /// <c>$gte</c> nem <c>$lt</c> na linguagem de consulta. "Aviso final enviado" usa
    /// <c>finalNoticeSentAt</c>, que só existe quando o aviso é do ciclo atual.
    /// </summary>
    public static BsonDocument BuildUserActivityRangeMatch(UserActivityAdminFilter filter)
    {
        if (filter.OnlyWithoutPresence)
        {
            return new BsonDocument("withoutPresence", true);
        }

        if (filter.OnlyFinalNoticeSent)
        {
            return new BsonDocument("finalNoticeSentAt", new BsonDocument("$type", "date"));
        }

        var lastAccess = new BsonDocument();
        if (filter.LastAccessFromUtc is { } from)
            lastAccess.Add("$gte", from);
        if (filter.LastAccessBeforeUtc is { } before)
            lastAccess.Add("$lt", before);

        return lastAccess.ElementCount == 0
            ? new BsonDocument()
            : new BsonDocument("presence.lastAccessAt", lastAccess);
    }

    private static UserActivityAdminPage MapUserActivityPage(BsonDocument result)
    {
        var items = result["items"].AsBsonArray.Select(value =>
        {
            var document = value.AsBsonDocument;
            return new UserActivityAdminRecord
            {
                UserId = document["_id"].ToString()!,
                Name = StringOrNull(document, "name") ?? string.Empty,
                FullName = StringOrNull(document, "fullName"),
                Email = StringOrNull(document, "email") ?? string.Empty,
                UserCreatedAt = document.TryGetValue("createdAt", out var createdAt) && createdAt.IsValidDateTime
                    ? createdAt.ToUniversalTime()
                    : DateTime.MinValue,
                Presence = document.TryGetValue("presence", out var presence) && presence.IsBsonDocument
                    ? BsonSerializer.Deserialize<UserPresence>(presence.AsBsonDocument)
                    : null,
                ReminderSentAt = DateOrNull(document, "reminderSentAt"),
                FinalNoticeSentAt = DateOrNull(document, "finalNoticeSentAt"),
                DeletionEligibleAt = DateOrNull(document, "deletionEligibleAt"),
                InactivityRemindersDisabledAt = DateOrNull(document, "inactivityRemindersDisabledAt"),
                NoticeFromPreviousCycle = document.TryGetValue("noticeFromPreviousCycle", out var previous)
                    && previous.IsBoolean
                    && previous.AsBoolean,
                LatestDeletionRequest = MapDeletionRequest(document),
            };
        }).ToList();

        var total = result["total"].AsBsonArray.FirstOrDefault()?.AsBsonDocument["count"].ToInt64() ?? 0;
        var summary = result["summary"].AsBsonArray.FirstOrDefault()?.AsBsonDocument;

        return new UserActivityAdminPage
        {
            Items = items,
            Total = total,
            Summary = summary is null
                ? new UserActivityAdminSummary()
                : new UserActivityAdminSummary
                {
                    Total = summary["total"].ToInt64(),
                    Last7Days = summary["last7Days"].ToInt64(),
                    Last30Days = summary["last30Days"].ToInt64(),
                    Over45Days = summary["over45Days"].ToInt64(),
                    Over60Days = summary["over60Days"].ToInt64(),
                    WithoutPresence = summary["withoutPresence"].ToInt64(),
                },
        };
    }

    private static UserActivityDeletionRequestRecord? MapDeletionRequest(BsonDocument document)
    {
        if (!document.TryGetValue("deletionRequest", out var value) || !value.IsBsonDocument)
            return null;

        var request = value.AsBsonDocument;
        if (!Enum.TryParse<InactiveAccountDeletionRequestStatus>(StringOrNull(request, "status"), out var status))
            return null;

        return new UserActivityDeletionRequestRecord
        {
            Status = status,
            RequestedAt = DateOrNull(request, "requestedAt") ?? DateTime.MinValue,
            FinishedAt = DateOrNull(request, "finishedAt"),
            CancelReason = StringOrNull(request, "cancelReason"),
            ErrorType = StringOrNull(request, "errorType"),
        };
    }

    private static string? StringOrNull(BsonDocument document, string field)
        => document.TryGetValue(field, out var value) && value.IsString ? value.AsString : null;

    private static DateTime? DateOrNull(BsonDocument document, string field)
        => document.TryGetValue(field, out var value) && value.IsValidDateTime ? value.ToUniversalTime() : null;

    private static BsonDocument CountWhen(params BsonValue[] conditions)
        => new("$sum", new BsonDocument("$cond", new BsonArray
        {
            conditions.Length == 1 ? conditions[0] : new BsonDocument("$and", new BsonArray(conditions)),
            1,
            0,
        }));

    private async Task UpsertAsync(string userId, BsonDocument stage)
    {
        var update = Builders<UserPresence>.Update.Pipeline(
            PipelineDefinition<UserPresence, UserPresence>.Create(new[] { stage }));
        var options = new UpdateOptions { IsUpsert = true };

        try
        {
            await Collection.UpdateOneAsync(BuildUserFilter(userId), update, options);
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            // Dois primeiros acessos simultâneos: o outro já criou o documento; agora a mesma
            // atualização encontra o documento e só incrementa.
            await Collection.UpdateOneAsync(BuildUserFilter(userId), update, options);
        }
    }

    // Soma um dia só quando o dia de Brasília mudou desde o último acesso contado
    private static BsonDocument ActiveDaysCountExpression(string activeDay)
    {
        var current = IfNull("$activeDaysCount", 0);
        return new BsonDocument("$cond", new BsonArray
        {
            new BsonDocument("$eq", new BsonArray { "$lastActiveDay", Literal(activeDay) }),
            current,
            new BsonDocument("$add", new BsonArray { current, 1 }),
        });
    }

    private static BsonDocument IfNull(string field, BsonValue fallback)
        => new("$ifNull", new BsonArray { field, fallback });

    private static BsonDocument Literal(string value) => new("$literal", value);
}
