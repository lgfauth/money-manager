using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Infrastructure.Repositories;
using Xunit;

namespace MoneyManager.Tests.Infrastructure.Repositories;

public class EmailOutboxRepositoryTests
{
    private const string Id = "6650a1b2c3d4e5f6a7b8c9d0";
    private static readonly DateTime Now = new(2026, 12, 7, 15, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void CollectionName_ShouldBeEmailOutbox()
    {
        Assert.Equal("email_outbox", EmailOutboxRepository.CollectionName);
    }

    [Fact]
    public void BuildDueFilter_ShouldMatchPendingItemsWhoseNextAttemptIsDue()
    {
        // Act
        var filter = Render(EmailOutboxRepository.BuildDueFilter(Now));

        // Assert
        Assert.Equal(new BsonDocument
        {
            { "status", "Pending" },
            { "nextAttemptAt", new BsonDocument("$lte", Now) },
        }, filter);
    }

    [Fact]
    public void BuildClaimSort_ShouldTakeTheOldestFirst()
    {
        // Act
        var sort = EmailOutboxRepository.BuildClaimSort().Render(RenderArgs());

        // Assert
        Assert.Equal(new BsonDocument { { "nextAttemptAt", 1 }, { "createdAt", 1 } }, sort);
    }

    [Fact]
    public void BuildClaimUpdate_ShouldMoveToSendingAndCountTheAttempt()
    {
        // Act
        var update = Render(EmailOutboxRepository.BuildClaimUpdate(Now));

        // Assert
        Assert.Equal(new BsonDocument
        {
            { "status", "Sending" },
            { "sendingStartedAt", Now },
            { "updatedAt", Now },
        }, update["$set"].AsBsonDocument);
        Assert.Equal(new BsonDocument("attempts", 1), update["$inc"].AsBsonDocument);
    }

    [Fact]
    public void BuildSendingFilter_ShouldRequireTheItemToStillBeSending()
    {
        // Act
        var filter = Render(EmailOutboxRepository.BuildSendingFilter(Id));

        // Assert
        Assert.Equal(new BsonDocument { { "_id", ObjectId.Parse(Id) }, { "status", "Sending" } }, filter);
    }

    [Fact]
    public void BuildStuckFilter_ShouldMatchItemsSendingSinceBeforeTheLimit()
    {
        // Act
        var filter = Render(EmailOutboxRepository.BuildStuckFilter(Now));

        // Assert
        Assert.Equal(new BsonDocument
        {
            { "status", "Sending" },
            { "sendingStartedAt", new BsonDocument("$lt", Now) },
        }, filter);
    }

    [Fact]
    public void BuildSentUpdate_ShouldMarkSentAndEraseThePlaceholders()
    {
        // Act
        var pipeline = RenderPipeline(EmailOutboxRepository.BuildSentUpdate(Now));

        // Assert — os valores e os cabeçalhos (link com token) saem do documento; o endereço sai
        // só do item sem dono
        Assert.Equal(2, pipeline.Count);
        Assert.Equal(new BsonDocument
        {
            { "status", "Sent" },
            { "sentAt", Now },
            { "updatedAt", Now },
            { "toEmail", EmailOutboxRepository.BuildKeepRecipientOnlyWithOwnerExpression() },
        }, pipeline[0]["$set"].AsBsonDocument);
        Assert.Equal(
            new BsonArray { "placeholders", "headers", "sendingStartedAt", "failureReason" },
            pipeline[1]["$unset"].AsBsonArray);
    }

    [Fact]
    public void BuildRetryUpdate_ShouldReturnToPendingWithNextAttemptAndReason()
    {
        // Act
        var update = Render(EmailOutboxRepository.BuildRetryUpdate(Now.AddMinutes(5), "Resend respondeu 503", Now));

        // Assert — os valores ficam para a próxima tentativa
        Assert.Equal(new BsonDocument
        {
            { "status", "Pending" },
            { "nextAttemptAt", Now.AddMinutes(5) },
            { "failureReason", "Resend respondeu 503" },
            { "updatedAt", Now },
        }, update["$set"].AsBsonDocument);
        Assert.Equal(new BsonDocument("sendingStartedAt", 1), update["$unset"].AsBsonDocument);
    }

    [Fact]
    public void BuildFailedUpdate_ShouldMarkFailedAndEraseThePlaceholders()
    {
        // Act
        var pipeline = RenderPipeline(EmailOutboxRepository.BuildFailedUpdate("Resend respondeu 422", Now));

        // Assert — o motivo vai como literal (nunca lido como campo)
        Assert.Equal(2, pipeline.Count);
        Assert.Equal(new BsonDocument
        {
            { "status", "Failed" },
            { "failureReason", new BsonDocument("$literal", "Resend respondeu 422") },
            { "updatedAt", Now },
            { "toEmail", EmailOutboxRepository.BuildKeepRecipientOnlyWithOwnerExpression() },
        }, pipeline[0]["$set"].AsBsonDocument);
        Assert.Equal(new BsonArray { "placeholders", "headers", "sendingStartedAt" }, pipeline[1]["$unset"].AsBsonArray);
    }

    [Fact]
    public void BuildKeepRecipientOnlyWithOwnerExpression_ShouldKeepTheAddressOnlyWithNonEmptyUserId()
    {
        // Act
        var expression = EmailOutboxRepository.BuildKeepRecipientOnlyWithOwnerExpression();

        // Assert — userId ausente, nulo ou vazio: o campo é removido ($$REMOVE), não fica nulo
        Assert.Equal(
            BsonDocument.Parse(@"{ $cond: [
                { $and: [ { $eq: [{ $type: '$userId' }, 'string'] }, { $ne: ['$userId', ''] } ] },
                '$toEmail',
                '$$REMOVE' ] }"),
            expression);
    }

    [Fact]
    public void BuildReturnToQueueUpdate_ShouldReturnToPendingWithoutCountingTheAttempt()
    {
        // Act
        var update = Render(EmailOutboxRepository.BuildReturnToQueueUpdate(Now));

        // Assert
        Assert.Equal(new BsonDocument { { "status", "Pending" }, { "nextAttemptAt", Now }, { "updatedAt", Now } }, update["$set"].AsBsonDocument);
        Assert.Equal(new BsonDocument("attempts", -1), update["$inc"].AsBsonDocument);
    }

    [Fact]
    public void BuildUserTypeSinceFilter_ShouldFilterByUserTypeAndCreation()
    {
        // Act
        var filter = Render(EmailOutboxRepository.BuildUserTypeSinceFilter("user-1", EmailType.PasswordReset, Now));

        // Assert
        Assert.Equal(new BsonDocument
        {
            { "userId", "user-1" },
            { "type", "PasswordReset" },
            { "createdAt", new BsonDocument("$gte", Now) },
        }, filter);
    }

    [Fact]
    public void Serialization_ShouldStoreEnumsAsTextAndOmitEmptyOptionalFields()
    {
        // Arrange
        var item = new EmailOutboxItem
        {
            Id = Id,
            UserId = null,
            ToEmail = "a@b.com",
            Type = EmailType.EmailConfirmation,
            Placeholders = null,
        };

        // Act
        var document = item.ToBsonDocument();

        // Assert
        Assert.Equal("EmailConfirmation", document["type"].AsString);
        Assert.Equal("Pending", document["status"].AsString);
        Assert.False(document.Contains("userId"));
        Assert.False(document.Contains("placeholders"));
        Assert.False(document.Contains("headers"));
        Assert.False(document.Contains("sendingStartedAt"));
        Assert.False(document.Contains("failureReason"));
        Assert.False(document.Contains("sentAt"));
    }

    [Fact]
    public void Serialization_WithHeaders_ShouldStoreThemByName()
    {
        // Arrange
        var item = new EmailOutboxItem
        {
            Id = Id,
            ToEmail = "a@b.com",
            Type = EmailType.InactivityReminder,
            Headers = new Dictionary<string, string> { ["List-Unsubscribe-Post"] = "List-Unsubscribe=One-Click" },
        };

        // Act
        var document = item.ToBsonDocument();
        var restored = BsonSerializer.Deserialize<EmailOutboxItem>(document);

        // Assert
        Assert.Equal(new BsonDocument("List-Unsubscribe-Post", "List-Unsubscribe=One-Click"), document["headers"].AsBsonDocument);
        Assert.Equal(item.Headers, restored.Headers);
    }

    private static RenderArgs<EmailOutboxItem> RenderArgs() =>
        new(BsonSerializer.LookupSerializer<EmailOutboxItem>(), BsonSerializer.SerializerRegistry);

    private static BsonDocument Render(FilterDefinition<EmailOutboxItem> filter) => filter.Render(RenderArgs());

    private static BsonDocument Render(UpdateDefinition<EmailOutboxItem> update) => update.Render(RenderArgs()).AsBsonDocument;

    private static BsonArray RenderPipeline(UpdateDefinition<EmailOutboxItem> update) => update.Render(RenderArgs()).AsBsonArray;
}
