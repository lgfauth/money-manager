using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;
using MoneyManager.Domain.Entities;
using MoneyManager.Infrastructure.Repositories;
using Xunit;

namespace MoneyManager.Tests.Infrastructure.Repositories;

public class InactiveAccountDeletionRequestRepositoryTests
{
    private const string Id = "6650a1b2c3d4e5f6a7b8c9d0";
    private static readonly DateTime Now = new(2026, 12, 8, 15, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void CollectionName_ShouldBeInactiveAccountDeletionRequests()
    {
        Assert.Equal("inactive_account_deletion_requests", InactiveAccountDeletionRequestRepository.CollectionName);
    }

    [Fact]
    public void BuildActiveByUserFilter_ShouldMatchTheUsersActiveRequest()
    {
        // Act
        var filter = Render(InactiveAccountDeletionRequestRepository.BuildActiveByUserFilter("user-1"));

        // Assert
        Assert.Equal(new BsonDocument { { "userId", "user-1" }, { "isActive", true } }, filter);
    }

    [Fact]
    public void BuildPendingFilter_ShouldMatchOnlyPendingRequests()
    {
        // Act
        var filter = Render(InactiveAccountDeletionRequestRepository.BuildPendingFilter());

        // Assert
        Assert.Equal(new BsonDocument("status", "Pending"), filter);
    }

    [Fact]
    public void BuildClaimSort_ShouldTakeTheOldestRequestFirst()
    {
        // Act
        var sort = InactiveAccountDeletionRequestRepository.BuildClaimSort().Render(RenderArgs());

        // Assert
        Assert.Equal(new BsonDocument("requestedAt", 1), sort);
    }

    [Fact]
    public void BuildClaimUpdate_ShouldMoveToProcessingMarkTheStartAndCountTheAttempt()
    {
        // Act
        var update = Render(InactiveAccountDeletionRequestRepository.BuildClaimUpdate(Now));

        // Assert
        Assert.Equal(new BsonDocument
        {
            { "status", "Processing" },
            { "startedAt", Now },
            { "updatedAt", Now },
        }, update["$set"].AsBsonDocument);
        Assert.Equal(new BsonDocument("attempts", 1), update["$inc"].AsBsonDocument);
    }

    [Fact]
    public void BuildProcessingFilter_ShouldRequireTheRequestToStillBeProcessing()
    {
        // Act
        var filter = Render(InactiveAccountDeletionRequestRepository.BuildProcessingFilter(Id));

        // Assert
        Assert.Equal(new BsonDocument { { "_id", ObjectId.Parse(Id) }, { "status", "Processing" } }, filter);
    }

    [Fact]
    public void BuildStuckFilter_ShouldMatchRequestsProcessingSinceBeforeTheLimit()
    {
        // Act
        var filter = Render(InactiveAccountDeletionRequestRepository.BuildStuckFilter(Now));

        // Assert
        Assert.Equal(new BsonDocument
        {
            { "status", "Processing" },
            { "startedAt", new BsonDocument("$lt", Now) },
        }, filter);
    }

    [Fact]
    public void BuildRequeueUpdate_ShouldReturnToPendingStillActive()
    {
        // Act
        var update = Render(InactiveAccountDeletionRequestRepository.BuildRequeueUpdate(Now));

        // Assert — continua no índice de pedidos ativos
        Assert.Equal(new BsonDocument { { "status", "Pending" }, { "updatedAt", Now } }, update["$set"].AsBsonDocument);
        Assert.Equal(new BsonDocument("startedAt", 1), update["$unset"].AsBsonDocument);
    }

    [Fact]
    public void BuildCompleteUpdate_ShouldStoreCountsAndLeaveTheActiveIndex()
    {
        // Arrange
        var counts = new Dictionary<string, long> { ["transactions"] = 10, ["accounts"] = 2 };

        // Act
        var update = Render(InactiveAccountDeletionRequestRepository.BuildCompleteUpdate(counts, 12, Now));

        // Assert
        Assert.Equal(new BsonDocument
        {
            { "status", "Completed" },
            { "isActive", false },
            { "finishedAt", Now },
            { "updatedAt", Now },
            { "deletedCounts", new BsonDocument { { "transactions", 10L }, { "accounts", 2L } } },
            { "totalDeleted", 12L },
        }, update["$set"].AsBsonDocument);
    }

    [Fact]
    public void BuildCancelUpdate_ShouldStoreTheRuleCodeAndLeaveTheActiveIndex()
    {
        // Act
        var update = Render(InactiveAccountDeletionRequestRepository.BuildCancelUpdate("ReturnedAfterNotice", Now));

        // Assert
        Assert.Equal(new BsonDocument
        {
            { "status", "Cancelled" },
            { "isActive", false },
            { "finishedAt", Now },
            { "updatedAt", Now },
            { "cancelReason", "ReturnedAfterNotice" },
        }, update["$set"].AsBsonDocument);
    }

    [Fact]
    public void BuildFailUpdate_ShouldStoreOnlyTheErrorTypeAndLeaveTheActiveIndex()
    {
        // Act
        var update = Render(InactiveAccountDeletionRequestRepository.BuildFailUpdate("MongoException", Now));

        // Assert
        Assert.Equal(new BsonDocument
        {
            { "status", "Failed" },
            { "isActive", false },
            { "finishedAt", Now },
            { "updatedAt", Now },
            { "errorType", "MongoException" },
        }, update["$set"].AsBsonDocument);
    }

    [Fact]
    public void Entity_ShouldSerializeOnlyIdsCodesAndCountsWithStatusAsText()
    {
        // Arrange
        var request = new InactiveAccountDeletionRequest
        {
            Id = Id,
            UserId = "507f1f77bcf86cd799439011",
            RequestedBy = "admin",
            Reason = "Conta inativa há mais de 75 dias",
            RequestedAt = Now,
            UpdatedAt = Now,
        };

        // Act
        var document = request.ToBsonDocument();

        // Assert — campos vazios não são gravados
        Assert.Equal("Pending", document["status"].AsString);
        Assert.True(document["isActive"].AsBoolean);
        Assert.Equal(0, document["attempts"].AsInt32);
        foreach (var absent in new[] { "cancelReason", "errorType", "deletedCounts", "totalDeleted", "deletedEmailQueuedAt", "startedAt", "finishedAt" })
            Assert.False(document.Contains(absent), absent);
        Assert.Equal(
            new[] { "_id", "userId", "requestedBy", "reason", "status", "isActive", "attempts", "requestedAt", "updatedAt" },
            document.Names.ToArray());
    }

    private static RenderArgs<InactiveAccountDeletionRequest> RenderArgs() =>
        new(BsonSerializer.LookupSerializer<InactiveAccountDeletionRequest>(), BsonSerializer.SerializerRegistry);

    private static BsonDocument Render(FilterDefinition<InactiveAccountDeletionRequest> filter) => filter.Render(RenderArgs());

    private static BsonDocument Render(UpdateDefinition<InactiveAccountDeletionRequest> update) => update.Render(RenderArgs()).AsBsonDocument;
}
