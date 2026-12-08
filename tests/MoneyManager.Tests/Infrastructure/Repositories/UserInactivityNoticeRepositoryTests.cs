using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Interfaces;
using MoneyManager.Infrastructure.Repositories;
using Xunit;

namespace MoneyManager.Tests.Infrastructure.Repositories;

public class UserInactivityNoticeRepositoryTests
{
    private const string UserId = "6650a1b2c3d4e5f6a7b8c9d0";
    private static readonly DateTime Now = new(2026, 12, 7, 13, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Cycle = Now.AddDays(-50);

    private static readonly InactivityNoticeCandidateQuery Query = new()
    {
        ReminderReferenceAtOrBeforeUtc = Now.AddDays(-45),
        FinalNoticeReferenceAtOrBeforeUtc = Now.AddDays(-60),
        ReminderSentAtOrBeforeUtc = Now.AddDays(-7),
        FallbackReferenceUtc = Now.AddDays(-400),
        Limit = 50,
    };

    [Fact]
    public void CollectionName_ShouldBeUserInactivityNotices()
    {
        Assert.Equal("user_inactivity_notices", UserInactivityNoticeRepository.CollectionName);
    }

    // --- Entidade ---

    [Fact]
    public void Serialization_ShouldUseCamelCaseAndOmitEmptyDates()
    {
        // Arrange
        var notice = new UserInactivityNotice { UserId = UserId, CycleAccessAt = Cycle, ReminderSentAt = Now, CreatedAt = Now, UpdatedAt = Now };

        // Act
        var document = notice.ToBsonDocument();

        // Assert
        Assert.Equal(UserId, document["userId"].AsString);
        Assert.Equal(new BsonDateTime(Cycle), document["cycleAccessAt"]);
        Assert.Equal(new BsonDateTime(Now), document["reminderSentAt"]);
        Assert.False(document.Contains("finalNoticeSentAt"));
        Assert.False(document.Contains("deletionEligibleAt"));
    }

    [Theory]
    [InlineData(-1, true)]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public void IsSameCycle_ShouldBeFalseOnlyWhenReferenceIsAfterCycle(int offsetSeconds, bool expected)
    {
        var notice = new UserInactivityNotice { CycleAccessAt = Cycle };
        Assert.Equal(expected, notice.IsSameCycle(Cycle.AddSeconds(offsetSeconds)));
    }

    // --- Reservas ---

    [Fact]
    public void BuildReserveReminderFilter_ShouldAcceptNoCycleOldCycleOrCycleWithoutNotices()
    {
        // Act
        var filter = Render(UserInactivityNoticeRepository.BuildReserveReminderFilter(UserId, Cycle));

        // Assert
        Assert.Equal(
            new BsonDocument
            {
                { "userId", UserId },
                {
                    "$or", new BsonArray
                    {
                        new BsonDocument("cycleAccessAt", new BsonDocument("$lt", Cycle)),
                        new BsonDocument("cycleAccessAt", new BsonDocument("$exists", false)),
                        new BsonDocument { { "reminderSentAt", BsonNull.Value }, { "finalNoticeSentAt", BsonNull.Value } },
                    }
                },
            },
            filter);
    }

    [Fact]
    public void BuildReserveReminderUpdate_ShouldSetCycleAndReminderAndClearFinalNoticeDates()
    {
        // Act
        var update = Render(UserInactivityNoticeRepository.BuildReserveReminderUpdate(Cycle, Now));

        // Assert
        Assert.Equal(
            new BsonDocument
            {
                { "$set", new BsonDocument { { "cycleAccessAt", Cycle }, { "reminderSentAt", Now }, { "updatedAt", Now } } },
                { "$unset", new BsonDocument { { "finalNoticeSentAt", 1 }, { "deletionEligibleAt", 1 } } },
                { "$setOnInsert", new BsonDocument("createdAt", Now) },
            },
            update);
    }

    [Fact]
    public void BuildReserveFinalNoticeFilter_ShouldAcceptNoCycleOldCycleOrCycleWithoutFinalNotice()
    {
        // Act
        var filter = Render(UserInactivityNoticeRepository.BuildReserveFinalNoticeFilter(UserId, Cycle));

        // Assert
        Assert.Equal(
            new BsonDocument
            {
                { "userId", UserId },
                {
                    "$or", new BsonArray
                    {
                        new BsonDocument("cycleAccessAt", new BsonDocument("$lt", Cycle)),
                        new BsonDocument("cycleAccessAt", new BsonDocument("$exists", false)),
                        new BsonDocument("finalNoticeSentAt", BsonNull.Value),
                    }
                },
            },
            filter);
    }

    [Fact]
    public void BuildReserveFinalNoticeStage_ShouldKeepReminderOnlyFromSameCycle()
    {
        // Act
        var set = UserInactivityNoticeRepository.BuildReserveFinalNoticeStage(Cycle, Now, Now.AddDays(15))["$set"].AsBsonDocument;

        // Assert — lembrete de ciclo anterior (ou documento novo) é removido no mesmo update
        Assert.Equal(
            BsonDocument.Parse("{ $cond: [ { $lt: ['$cycleAccessAt', ISODate('2026-10-18T13:00:00Z')] }, '$$REMOVE', '$reminderSentAt' ] }"),
            set["reminderSentAt"]);
        Assert.Equal(new BsonDateTime(Cycle), set["cycleAccessAt"]);
        Assert.Equal(new BsonDateTime(Now), set["finalNoticeSentAt"]);
        Assert.Equal(new BsonDateTime(Now.AddDays(15)), set["deletionEligibleAt"]);
        Assert.Equal(BsonDocument.Parse("{ $ifNull: ['$createdAt', ISODate('2026-12-07T13:00:00Z')] }"), set["createdAt"]);
        Assert.Equal(new BsonDateTime(Now), set["updatedAt"]);
    }

    // --- Seleção dos candidatos ---

    [Fact]
    public void BuildCandidateStages_ShouldStartFromUndeletedUsersWithEmailAndProjectOnlyNameAndEmail()
    {
        // Act
        var stages = UserInactivityNoticeRepository.BuildCandidateStages(Query);

        // Assert — excluídos fora; sem senha, tokens ou chave bancária na projeção
        Assert.Equal(
            BsonDocument.Parse("{ $match: { isDeleted: { $ne: true }, email: { $type: 'string', $ne: '' } } }"),
            stages[0]);
        Assert.Equal(
            BsonDocument.Parse("{ $project: { name: 1, email: 1, userIdText: { $toString: '$_id' } } }"),
            stages[1]);
    }

    [Fact]
    public void BuildCandidateStages_ShouldDropUsersWithPremiumInForce()
    {
        // Act
        var stages = UserInactivityNoticeRepository.BuildCandidateStages(Query);

        // Assert
        var lookup = stages[2]["$lookup"].AsBsonDocument;
        Assert.Equal("subscriptions", lookup["from"].AsString);
        Assert.Equal("premiumInForce", lookup["as"].AsString);
        Assert.Equal(
            new BsonDocument("$match", UserInactivityNoticeRepository.BuildPremiumInForceMatch()),
            lookup["pipeline"].AsBsonArray[1]);
        Assert.Equal(BsonDocument.Parse("{ $match: { premiumInForce: { $size: 0 } } }"), stages[3]);
    }

    [Fact]
    public void BuildPremiumInForceMatch_ShouldCoverPremiumTrialActiveAndPastDueOnly()
    {
        // Assert — Expired (3) e Cancelled (4) recebem os avisos
        Assert.Equal(
            BsonDocument.Parse("{ isDeleted: { $ne: true }, plan: 1, status: { $in: [0, 1, 2] } }"),
            UserInactivityNoticeRepository.BuildPremiumInForceMatch());
    }

    [Fact]
    public void Subscription_ShouldStorePlanAndStatusAsNumbers()
    {
        // A seleção compara plano e situação como número: confere como a assinatura é gravada
        var document = new Subscription { UserId = UserId, Plan = PlanType.Premium, Status = SubscriptionStatus.PastDue }.ToBsonDocument();

        Assert.Equal(new BsonInt32((int)PlanType.Premium), document["plan"]);
        Assert.Equal(new BsonInt32((int)SubscriptionStatus.PastDue), document["status"]);
    }

    [Fact]
    public void BuildCandidateStages_ShouldJoinPresenceNoticeAndRemindersPreference()
    {
        // Act
        var stages = UserInactivityNoticeRepository.BuildCandidateStages(Query);

        // Assert
        Assert.Equal(
            BsonDocument.Parse("{ $lookup: { from: 'user_presences', localField: 'userIdText', foreignField: 'userId', as: 'presences' } }"),
            stages[4]);
        Assert.Equal(
            BsonDocument.Parse("{ $lookup: { from: 'user_inactivity_notices', localField: 'userIdText', foreignField: 'userId', as: 'notices' } }"),
            stages[5]);

        var settingsLookup = stages[6]["$lookup"].AsBsonDocument;
        Assert.Equal("user_settings", settingsLookup["from"].AsString);
        Assert.Equal(
            BsonDocument.Parse("{ $match: { inactivityRemindersDisabledAt: { $type: 'date' } } }"),
            settingsLookup["pipeline"].AsBsonArray[1]);
    }

    [Fact]
    public void BuildCandidateStages_ShouldUsePresenceThenRecordedCycleThenFallbackAsReference()
    {
        // Act
        var stages = UserInactivityNoticeRepository.BuildCandidateStages(Query);

        // Assert — sem referência nenhuma, o usuário fica de fora
        Assert.Equal(
            BsonDocument.Parse(
                "{ $set: { reference: { $ifNull: ['$presence.lastAccessAt', " +
                "{ $ifNull: ['$notice.cycleAccessAt', ISODate('2025-11-02T13:00:00Z')] }] } } }"),
            stages[8]);
        Assert.Equal(BsonDocument.Parse("{ $match: { reference: { $type: 'date' } } }"), stages[9]);
    }

    [Fact]
    public void BuildCandidateStages_WithoutAnyPresence_ShouldUseNullFallback()
    {
        // Act
        var stages = UserInactivityNoticeRepository.BuildCandidateStages(new InactivityNoticeCandidateQuery
        {
            ReminderReferenceAtOrBeforeUtc = Query.ReminderReferenceAtOrBeforeUtc,
            FinalNoticeReferenceAtOrBeforeUtc = Query.FinalNoticeReferenceAtOrBeforeUtc,
            ReminderSentAtOrBeforeUtc = Query.ReminderSentAtOrBeforeUtc,
            FallbackReferenceUtc = null,
            Limit = 50,
        });

        // Assert
        Assert.Equal(
            BsonDocument.Parse("{ $set: { reference: { $ifNull: ['$presence.lastAccessAt', { $ifNull: ['$notice.cycleAccessAt', null] }] } } }"),
            stages[8]);
    }

    [Fact]
    public void BuildCandidateStages_ShouldTreatRecordedDatesAsValidOnlyInSameCycle()
    {
        // Act
        var stages = UserInactivityNoticeRepository.BuildCandidateStages(Query);

        // Assert
        Assert.Equal(
            BsonDocument.Parse(
                "{ $set: { sameCycle: { $and: [ { $eq: [{ $type: '$notice.cycleAccessAt' }, 'date'] }, " +
                "{ $lte: ['$reference', '$notice.cycleAccessAt'] } ] } } }"),
            stages[10]);
        Assert.Equal(
            BsonDocument.Parse(
                "{ $set: { reminderSent: { $and: ['$sameCycle', { $eq: [{ $type: '$notice.reminderSentAt' }, 'date'] }] }, " +
                "finalSent: { $and: ['$sameCycle', { $eq: [{ $type: '$notice.finalNoticeSentAt' }, 'date'] }] } } }"),
            stages[11]);
    }

    [Fact]
    public void BuildCandidateStages_ShouldApplyPolicyLimitsToDecideTheNotice()
    {
        // Act
        var stages = UserInactivityNoticeRepository.BuildCandidateStages(Query);

        // Assert — aviso final avaliado antes do lembrete, com os limites da consulta
        var branches = stages[12]["$set"]["noticeKind"]["$switch"]["branches"].AsBsonArray;
        Assert.Equal(
            BsonDocument.Parse(
                "{ case: { $and: [ { $not: ['$finalSent'] }, " +
                "{ $lte: ['$reference', ISODate('2026-10-08T13:00:00Z')] }, " +
                "{ $cond: ['$reminderSent', { $lte: ['$notice.reminderSentAt', ISODate('2026-11-30T13:00:00Z')] }, '$remindersDisabled'] } ] }, " +
                "then: 'finalNotice' }"),
            branches[0]);
        Assert.Equal(
            BsonDocument.Parse(
                "{ case: { $and: [ { $not: ['$finalSent'] }, { $not: ['$reminderSent'] }, { $not: ['$remindersDisabled'] }, " +
                "{ $lte: ['$reference', ISODate('2026-10-23T13:00:00Z')] } ] }, then: 'reminder' }"),
            branches[1]);
        Assert.Equal(BsonDocument.Parse("{ $match: { noticeKind: { $ne: null } } }"), stages[13]);
    }

    [Fact]
    public void BuildCandidateFacetStage_ShouldPutFinalNoticesFirstThenOldestReferenceAndLimit()
    {
        // Act
        var facet = UserInactivityNoticeRepository.BuildCandidateFacetStage(20)["$facet"].AsBsonDocument;

        // Assert
        var items = facet["items"].AsBsonArray;
        Assert.Equal(
            BsonDocument.Parse("{ $set: { noticePriority: { $cond: [{ $eq: ['$noticeKind', 'finalNotice'] }, 0, 1] } } }"),
            items[0]);
        Assert.Equal(BsonDocument.Parse("{ $sort: { noticePriority: 1, reference: 1, _id: 1 } }"), items[1]);
        Assert.Equal(BsonDocument.Parse("{ $limit: 20 }"), items[2]);

        // Só o necessário para o e-mail e a regra
        Assert.Equal(new[] { "name", "email", "reference", "remindersDisabled", "notice" }, items[3]["$project"].AsBsonDocument.Names);
        Assert.Equal(BsonDocument.Parse("{ total: [{ $count: 'count' }] }")["total"], facet["total"]);
    }

    [Fact]
    public void BuildCandidateStages_ShouldEndWithFacetUsingQueryLimit()
    {
        var stages = UserInactivityNoticeRepository.BuildCandidateStages(Query);
        Assert.Equal(UserInactivityNoticeRepository.BuildCandidateFacetStage(50), stages[^1]);
    }

    private static RenderArgs<UserInactivityNotice> RenderArgs() =>
        new(BsonSerializer.LookupSerializer<UserInactivityNotice>(), BsonSerializer.SerializerRegistry);

    private static BsonDocument Render(FilterDefinition<UserInactivityNotice> filter) => filter.Render(RenderArgs());

    private static BsonDocument Render(UpdateDefinition<UserInactivityNotice> update) => update.Render(RenderArgs()).AsBsonDocument;
}
