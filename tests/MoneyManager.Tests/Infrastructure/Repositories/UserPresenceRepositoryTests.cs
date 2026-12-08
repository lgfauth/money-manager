using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Interfaces;
using MoneyManager.Infrastructure.Repositories;
using Xunit;

namespace MoneyManager.Tests.Infrastructure.Repositories;

public class UserPresenceRepositoryTests
{
    private const string Day = "2026-12-07";
    private static readonly DateTime Now = new(2026, 12, 7, 15, 0, 0, DateTimeKind.Utc);

    // Mesma expressão nos dois upserts: soma um dia só quando o dia de Brasília mudou
    private static readonly BsonDocument ExpectedActiveDaysCount = BsonDocument.Parse(
        "{ $cond: [ { $eq: ['$lastActiveDay', { $literal: '2026-12-07' }] }, " +
        "{ $ifNull: ['$activeDaysCount', 0] }, " +
        "{ $add: [{ $ifNull: ['$activeDaysCount', 0] }, 1] } ] }");

    [Fact]
    public void CollectionName_ShouldBeUserPresences()
    {
        Assert.Equal("user_presences", UserPresenceRepository.CollectionName);
    }

    [Fact]
    public void BuildUserFilter_ShouldMatchByUserIdText()
    {
        // Act
        var filter = Render(UserPresenceRepository.BuildUserFilter("6650a1b2c3d4e5f6a7b8c9d0"));

        // Assert
        Assert.Equal(new BsonDocument("userId", "6650a1b2c3d4e5f6a7b8c9d0"), filter);
    }

    [Fact]
    public void BuildLoginStage_ShouldCountLoginAndKeepFirstLoginAndCreation()
    {
        // Act
        var set = UserPresenceRepository.BuildLoginStage(Now, Day, UserPlatform.Mobile)["$set"].AsBsonDocument;

        // Assert — primeiro login e criação só na primeira vez
        Assert.Equal(IfNull("$firstLoginAt", new BsonDateTime(Now)), set["firstLoginAt"]);
        Assert.Equal(IfNull("$createdAt", new BsonDateTime(Now)), set["createdAt"]);

        // Último login, último acesso e atualização sempre com o instante do login
        Assert.Equal(new BsonDateTime(Now), set["lastLoginAt"]);
        Assert.Equal(new BsonDateTime(Now), set["lastAccessAt"]);
        Assert.Equal(new BsonDateTime(Now), set["updatedAt"]);

        // Incremento atômico no próprio MongoDB (1 no primeiro login)
        Assert.Equal(BsonDocument.Parse("{ $add: [{ $ifNull: ['$loginCount', 0] }, 1] }"), set["loginCount"]);
        Assert.Equal(ExpectedActiveDaysCount, set["activeDaysCount"]);
        Assert.Equal(new BsonDocument("$literal", Day), set["lastActiveDay"]);
        Assert.Equal(new BsonDocument("$literal", "Mobile"), set["lastPlatform"]);
    }

    [Fact]
    public void BuildLoginStage_ShouldNotStoreUserAgentIpNameOrEmail()
    {
        // Act
        var fields = UserPresenceRepository.BuildLoginStage(Now, Day, UserPlatform.Desktop)["$set"].AsBsonDocument.Names;

        // Assert
        Assert.Equal(
            new[] { "firstLoginAt", "lastLoginAt", "lastAccessAt", "loginCount", "activeDaysCount", "lastActiveDay", "lastPlatform", "createdAt", "updatedAt" },
            fields);
    }

    [Fact]
    public void BuildSessionRefreshStage_ShouldUpdateAccessWithoutTouchingLoginFields()
    {
        // Act
        var set = UserPresenceRepository.BuildSessionRefreshStage(Now, Day, UserPlatform.Desktop)["$set"].AsBsonDocument;

        // Assert — login não é contado nem datado; sem documento prévio, nasce com loginCount = 0
        Assert.False(set.Contains("firstLoginAt"));
        Assert.False(set.Contains("lastLoginAt"));
        Assert.Equal(IfNull("$loginCount", 0), set["loginCount"]);

        Assert.Equal(new BsonDateTime(Now), set["lastAccessAt"]);
        Assert.Equal(new BsonDateTime(Now), set["updatedAt"]);
        Assert.Equal(IfNull("$createdAt", new BsonDateTime(Now)), set["createdAt"]);
        Assert.Equal(ExpectedActiveDaysCount, set["activeDaysCount"]);
        Assert.Equal(new BsonDocument("$literal", Day), set["lastActiveDay"]);
        Assert.Equal(new BsonDocument("$literal", "Desktop"), set["lastPlatform"]);
    }

    [Fact]
    public void UserPresence_ShouldDeserializeDocumentCreatedByRefreshWithoutLogin()
    {
        // Arrange — documento como o upsert de renovação o cria (sem firstLoginAt e lastLoginAt)
        var document = new BsonDocument
        {
            { "_id", ObjectId.GenerateNewId() },
            { "userId", "6650a1b2c3d4e5f6a7b8c9d0" },
            { "lastAccessAt", new BsonDateTime(Now) },
            { "loginCount", 0 },
            { "activeDaysCount", 1 },
            { "lastActiveDay", Day },
            { "lastPlatform", "Mobile" },
            { "createdAt", new BsonDateTime(Now) },
            { "updatedAt", new BsonDateTime(Now) },
        };

        // Act
        var presence = BsonSerializer.Deserialize<UserPresence>(document);

        // Assert
        Assert.Null(presence.FirstLoginAt);
        Assert.Null(presence.LastLoginAt);
        Assert.Equal(0, presence.LoginCount);
        Assert.Equal(UserPlatform.Mobile, presence.LastPlatform);
        Assert.Equal(Now, presence.LastAccessAt);
    }

    // --- Listagem de uso do Backoffice ---

    [Fact]
    public void BuildUserActivityBaseStages_ShouldSkipDeletedUsersProjectOnlyDisplayedFieldsAndJoinPresence()
    {
        // Act
        var stages = UserPresenceRepository.BuildUserActivityBaseStages(null);

        // Assert — excluídos fora; sem senha, tokens ou chave bancária na projeção
        Assert.Equal(9, stages.Count);
        Assert.Equal(BsonDocument.Parse("{ $match: { isDeleted: { $ne: true } } }"), stages[0]);
        var projection = stages[1]["$project"].AsBsonDocument;
        Assert.Equal(new[] { "name", "fullName", "email", "createdAt", "userIdText" }, projection.Names);
        Assert.Equal(new BsonDocument("$toString", "$_id"), projection["userIdText"]);

        // Presença pelo texto do _id do usuário
        Assert.Equal(
            BsonDocument.Parse("{ $lookup: { from: 'user_presences', localField: 'userIdText', foreignField: 'userId', as: 'presences' } }"),
            stages[2]);
        Assert.Equal(
            BsonDocument.Parse("{ $arrayElemAt: ['$presences', 0] }"),
            stages[5]["$set"]["presence"]);
        Assert.Equal(
            BsonDocument.Parse("{ $eq: [{ $size: '$presences' }, 0] }"),
            stages[5]["$set"]["withoutPresence"]);
        Assert.Equal(
            BsonDocument.Parse("{ $unset: ['presences', 'userIdText', 'notices', 'settings', 'notice', 'noticeInCurrentCycle'] }"),
            stages[8]);
    }

    [Fact]
    public void BuildUserActivityBaseStages_ShouldJoinOnlyTheNeededNoticeAndSettingsFields()
    {
        // Act
        var stages = UserPresenceRepository.BuildUserActivityBaseStages(null);

        // Assert — controle de avisos: um documento, só as datas
        Assert.Equal(
            BsonDocument.Parse(@"{ $lookup: {
                from: 'user_inactivity_notices', let: { userId: '$userIdText' },
                pipeline: [
                    { $match: { $expr: { $eq: ['$userId', '$$userId'] } } },
                    { $limit: 1 },
                    { $project: { _id: 0, cycleAccessAt: 1, reminderSentAt: 1, finalNoticeSentAt: 1, deletionEligibleAt: 1 } } ],
                as: 'notices' } }"),
            stages[3]);

        // Configurações: só a preferência de lembretes
        Assert.Equal(
            BsonDocument.Parse(@"{ $lookup: {
                from: 'user_settings', let: { userId: '$userIdText' },
                pipeline: [
                    { $match: { $expr: { $eq: ['$userId', '$$userId'] } } },
                    { $limit: 1 },
                    { $project: { _id: 0, inactivityRemindersDisabledAt: 1 } } ],
                as: 'settings' } }"),
            stages[4]);
        Assert.Equal(BsonDocument.Parse("{ $arrayElemAt: ['$notices', 0] }"), stages[5]["$set"]["notice"]);
        Assert.Equal(
            BsonDocument.Parse("{ $arrayElemAt: ['$settings.inactivityRemindersDisabledAt', 0] }"),
            stages[5]["$set"]["inactivityRemindersDisabledAt"]);
    }

    [Fact]
    public void BuildUserActivityBaseStages_ShouldKeepNoticeDatesOnlyForTheCurrentCycle()
    {
        // Act
        var stages = UserPresenceRepository.BuildUserActivityBaseStages(null);

        // Assert — ciclo atual: referência (último acesso ou, sem presença, a do próprio ciclo) não
        // posterior a cycleAccessAt, como UserInactivityNotice.IsSameCycle
        Assert.Equal(
            BsonDocument.Parse(@"{ $set: { noticeInCurrentCycle: { $and: [
                { $eq: [{ $type: '$notice.cycleAccessAt' }, 'date'] },
                { $lte: [{ $ifNull: ['$presence.lastAccessAt', '$notice.cycleAccessAt'] }, '$notice.cycleAccessAt'] } ] } } }"),
            stages[6]);

        // Fora do ciclo atual, os campos não existem (nem como nulo)
        var fields = stages[7]["$set"].AsBsonDocument;
        Assert.Equal(
            new[] { "reminderSentAt", "finalNoticeSentAt", "deletionEligibleAt", "noticeFromPreviousCycle" },
            fields.Names);
        foreach (var name in new[] { "reminderSentAt", "finalNoticeSentAt", "deletionEligibleAt" })
        {
            Assert.Equal(
                new BsonDocument("$cond", new BsonArray { "$noticeInCurrentCycle", $"$notice.{name}", "$$REMOVE" }),
                fields[name]);
        }
    }

    [Fact]
    public void BuildUserActivityBaseStages_ShouldFlagNoticeFromPreviousCycleWithoutReturningItsDates()
    {
        // Act
        var stages = UserPresenceRepository.BuildUserActivityBaseStages(null);

        // Assert — controle existente, fora do ciclo atual e com lembrete ou aviso final: a pessoa
        // voltou a acessar depois do aviso (especificação 015)
        Assert.Equal(
            BsonDocument.Parse(@"{ $and: [
                { $eq: [{ $type: '$notice.cycleAccessAt' }, 'date'] },
                { $not: ['$noticeInCurrentCycle'] },
                { $or: [
                    { $eq: [{ $type: '$notice.reminderSentAt' }, 'date'] },
                    { $eq: [{ $type: '$notice.finalNoticeSentAt' }, 'date'] } ] } ] }"),
            stages[7]["$set"]["noticeFromPreviousCycle"]);

        // O controle inteiro continua removido do resultado
        Assert.Contains("notice", stages[8]["$unset"].AsBsonArray.Select(v => v.AsString));
        Assert.DoesNotContain("noticeFromPreviousCycle", stages[8]["$unset"].AsBsonArray.Select(v => v.AsString));
    }

    [Fact]
    public void BuildUserActivityBaseStages_WithSearch_ShouldMatchNameFullNameOrEmailAsCaseInsensitiveLiteral()
    {
        // Act — caracteres de expressão regular tratados como texto
        var match = UserPresenceRepository.BuildUserActivityBaseStages("  a.b+c@(x)  ")[0]["$match"].AsBsonDocument;

        // Assert
        var alternatives = match["$or"].AsBsonArray.Select(v => v.AsBsonDocument).ToList();
        Assert.Equal(new[] { "name", "fullName", "email" }, alternatives.Select(a => a.Names.Single()));
        foreach (var alternative in alternatives)
        {
            var regex = alternative[0].AsBsonRegularExpression;
            Assert.Equal(@"a\.b\+c@\(x\)", regex.Pattern);
            Assert.Equal("i", regex.Options);
            Assert.Matches(new System.Text.RegularExpressions.Regex(regex.Pattern, System.Text.RegularExpressions.RegexOptions.IgnoreCase), "Fulano A.B+C@(X)");
            Assert.DoesNotMatch(new System.Text.RegularExpressions.Regex(regex.Pattern), "aXb+c@(x)");
        }
        Assert.Equal(new BsonDocument("$ne", true), match["isDeleted"]);
    }

    [Fact]
    public void BuildUserActivityRangeMatch_ShouldFilterByLastAccessBoundsOrMissingPresence()
    {
        // Arrange
        var from = Now.AddDays(-45);
        var before = Now.AddDays(-30);

        // Act
        var range = UserPresenceRepository.BuildUserActivityRangeMatch(new UserActivityAdminFilter { LastAccessFromUtc = from, LastAccessBeforeUtc = before });
        var noRecord = UserPresenceRepository.BuildUserActivityRangeMatch(new UserActivityAdminFilter { OnlyWithoutPresence = true });
        var all = UserPresenceRepository.BuildUserActivityRangeMatch(new UserActivityAdminFilter { Search = "ana" });

        // Assert
        Assert.Equal(
            new BsonDocument("presence.lastAccessAt", new BsonDocument { { "$gte", new BsonDateTime(from) }, { "$lt", new BsonDateTime(before) } }),
            range);
        Assert.Equal(new BsonDocument("withoutPresence", true), noRecord);
        Assert.Equal(new BsonDocument(), all);
    }

    [Fact]
    public void BuildUserActivityRangeMatch_FinalNoticeSent_ShouldRequireTheCurrentCycleFinalNotice()
    {
        // Act
        var match = UserPresenceRepository.BuildUserActivityRangeMatch(new UserActivityAdminFilter { OnlyFinalNoticeSent = true, Search = "ana" });

        // Assert — finalNoticeSentAt só existe quando o aviso é do ciclo atual
        Assert.Equal(BsonDocument.Parse("{ finalNoticeSentAt: { $type: 'date' } }"), match);
    }

    [Fact]
    public void BuildUserActivityFacetStage_FinalNoticeSent_ShouldSortByDeletionDateAndKeepSummaryWithoutRange()
    {
        // Arrange
        var filter = new UserActivityAdminFilter { OnlyFinalNoticeSent = true };
        var limits = new UserActivitySummaryLimits { Over60DaysBeforeUtc = Now.AddDays(-60) };

        // Act
        var facet = UserPresenceRepository.BuildUserActivityFacetStage(filter, limits, skip: 20, limit: 20)["$facet"].AsBsonDocument;
        var allFacet = UserPresenceRepository.BuildUserActivityFacetStage(new UserActivityAdminFilter(), limits, skip: 20, limit: 20)["$facet"].AsBsonDocument;

        // Assert — quem pode ser excluído primeiro vem antes; total da mesma faixa
        var items = facet["items"].AsBsonArray;
        Assert.Equal(BsonDocument.Parse("{ $match: { finalNoticeSentAt: { $type: 'date' } } }"), items[0]);
        Assert.Equal(BsonDocument.Parse("{ $sort: { deletionEligibleAt: 1, _id: 1 } }"), items[1]);
        Assert.Equal(new BsonDocument("$skip", 20), items[2]);
        Assert.Equal(new BsonDocument("$limit", 20), items[3]);
        Assert.Equal(items[0], facet["total"].AsBsonArray[0]);

        // Resumo igual ao das outras faixas
        Assert.Equal(allFacet["summary"], facet["summary"]);
    }

    [Fact]
    public void BuildUserActivityFacetStage_ShouldPageSortedItemsCountTotalAndSummarizeWithoutRange()
    {
        // Arrange
        var filter = new UserActivityAdminFilter { LastAccessBeforeUtc = Now.AddDays(-60) };
        var limits = new UserActivitySummaryLimits
        {
            Last7DaysFromUtc = Now.AddDays(-7),
            Last30DaysFromUtc = Now.AddDays(-30),
            Over45DaysBeforeUtc = Now.AddDays(-45),
            Over60DaysBeforeUtc = Now.AddDays(-60),
        };

        // Act
        var facet = UserPresenceRepository.BuildUserActivityFacetStage(filter, limits, skip: 40, limit: 20)["$facet"].AsBsonDocument;

        // Assert — página: faixa, mais tempo sem acesso primeiro e sem registro no fim
        var items = facet["items"].AsBsonArray;
        Assert.Equal(new BsonDocument("$match", UserPresenceRepository.BuildUserActivityRangeMatch(filter)), items[0]);
        Assert.Equal(BsonDocument.Parse("{ $sort: { withoutPresence: 1, 'presence.lastAccessAt': 1, createdAt: 1, _id: 1 } }"), items[1]);
        Assert.Equal(new BsonDocument("$skip", 40), items[2]);
        Assert.Equal(new BsonDocument("$limit", 20), items[3]);

        // Total da mesma faixa
        var total = facet["total"].AsBsonArray;
        Assert.Equal(items[0], total[0]);
        Assert.Equal(new BsonDocument("$count", "count"), total[1]);

        // Resumo sem a faixa; contagens por data só para quem tem presença
        var summary = facet["summary"].AsBsonArray;
        var group = Assert.Single(summary)["$group"].AsBsonDocument;
        var hasPresence = BsonDocument.Parse("{ $not: ['$withoutPresence'] }");
        Assert.Equal(CountWhen(hasPresence, new BsonDocument("$gte", new BsonArray { "$presence.lastAccessAt", limits.Last7DaysFromUtc })), group["last7Days"]);
        Assert.Equal(CountWhen(hasPresence, new BsonDocument("$gte", new BsonArray { "$presence.lastAccessAt", limits.Last30DaysFromUtc })), group["last30Days"]);
        Assert.Equal(CountWhen(hasPresence, new BsonDocument("$lt", new BsonArray { "$presence.lastAccessAt", limits.Over45DaysBeforeUtc })), group["over45Days"]);
        Assert.Equal(CountWhen(hasPresence, new BsonDocument("$lt", new BsonArray { "$presence.lastAccessAt", limits.Over60DaysBeforeUtc })), group["over60Days"]);
        Assert.Equal(BsonDocument.Parse("{ $sum: { $cond: ['$withoutPresence', 1, 0] } }"), group["withoutPresence"]);
        Assert.Equal(new BsonDocument("$sum", 1), group["total"]);
    }

    [Fact]
    public void BuildUserActivityFacetStage_ShouldJoinTheLatestDeletionRequestOnlyAfterThePageLimit()
    {
        // Act
        var facet = UserPresenceRepository.BuildUserActivityFacetStage(
            new UserActivityAdminFilter(), new UserActivitySummaryLimits(), skip: 0, limit: 20)["$facet"].AsBsonDocument;

        // Assert — pedidos consultados só para os itens da página; total e resumo sem o $lookup
        var items = facet["items"].AsBsonArray.Select(v => v.AsBsonDocument).ToList();
        var limitIndex = items.FindIndex(stage => stage.Contains("$limit"));
        var lookupIndex = items.FindIndex(stage => stage.Contains("$lookup"));
        Assert.True(lookupIndex > limitIndex);
        Assert.Equal(UserPresenceRepository.BuildLatestDeletionRequestStages(), items.Skip(limitIndex + 1).ToList());
        Assert.DoesNotContain("inactive_account_deletion_requests", facet["total"].ToJson());
        Assert.DoesNotContain("inactive_account_deletion_requests", facet["summary"].ToJson());
    }

    [Fact]
    public void BuildLatestDeletionRequestStages_ShouldTakeTheMostRecentRequestWithoutReasonOrAdmin()
    {
        // Act
        var stages = UserPresenceRepository.BuildLatestDeletionRequestStages();

        // Assert
        var lookup = stages[0]["$lookup"].AsBsonDocument;
        Assert.Equal("inactive_account_deletion_requests", lookup["from"].AsString);
        Assert.Equal(BsonDocument.Parse("{ userId: { $toString: '$_id' } }"), lookup["let"].AsBsonDocument);
        var pipeline = lookup["pipeline"].AsBsonArray;
        Assert.Equal(BsonDocument.Parse("{ $match: { $expr: { $eq: ['$userId', '$$userId'] } } }"), pipeline[0]);
        Assert.Equal(BsonDocument.Parse("{ $sort: { requestedAt: -1 } }"), pipeline[1]);
        Assert.Equal(BsonDocument.Parse("{ $limit: 1 }"), pipeline[2]);
        Assert.Equal(
            BsonDocument.Parse("{ $project: { _id: 0, status: 1, requestedAt: 1, finishedAt: 1, cancelReason: 1, errorType: 1 } }"),
            pipeline[3]);
        Assert.Equal(BsonDocument.Parse("{ $set: { deletionRequest: { $arrayElemAt: ['$deletionRequests', 0] } } }"), stages[1]);
        Assert.Equal(BsonDocument.Parse("{ $unset: 'deletionRequests' }"), stages[2]);
    }

    [Fact]
    public void BuildUserActivityFacetStage_ForAll_ShouldNotAddRangeMatch()
    {
        // Act
        var facet = UserPresenceRepository.BuildUserActivityFacetStage(
            new UserActivityAdminFilter(), new UserActivitySummaryLimits(), skip: 0, limit: 20)["$facet"].AsBsonDocument;

        // Assert
        Assert.True(facet["items"].AsBsonArray[0].AsBsonDocument.Contains("$sort"));
        Assert.Equal(new BsonDocument("$count", "count"), facet["total"].AsBsonArray.Single());
    }

    private static BsonDocument CountWhen(BsonDocument hasPresence, BsonDocument condition)
        => new("$sum", new BsonDocument("$cond", new BsonArray
        {
            new BsonDocument("$and", new BsonArray { hasPresence, condition }), 1, 0,
        }));

    private static BsonDocument IfNull(string field, BsonValue fallback)
        => new("$ifNull", new BsonArray { field, fallback });

    private static BsonDocument Render(FilterDefinition<UserPresence> filter)
        => filter.Render(new RenderArgs<UserPresence>(
            BsonSerializer.LookupSerializer<UserPresence>(),
            BsonSerializer.SerializerRegistry));
}
