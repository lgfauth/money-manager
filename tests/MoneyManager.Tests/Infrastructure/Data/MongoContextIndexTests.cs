using MongoDB.Bson;
using MongoDB.Driver;
using MoneyManager.Infrastructure.Data;
using Xunit;

namespace MoneyManager.Tests.Infrastructure.Data;

public class MongoContextIndexTests
{
    [Fact]
    public void BuildInvoiceImportFilesTtlIndex_ShouldExpireFilesAfter24Hours()
    {
        // Act
        var index = MongoContext.BuildInvoiceImportFilesTtlIndex();

        // Assert
        Assert.Equal(TimeSpan.FromHours(24), MongoContext.InvoiceImportFilesTtl);
        Assert.Equal(TimeSpan.FromHours(24), index.Options.ExpireAfter);
        Assert.Equal("createdAt_ttl", index.Options.Name);
    }

    [Fact]
    public void BuildStatementImportFilesTtlIndex_ShouldExpireFilesAfter24Hours()
    {
        // Act
        var index = MongoContext.BuildStatementImportFilesTtlIndex();

        // Assert
        Assert.Equal(TimeSpan.FromHours(24), MongoContext.StatementImportFilesTtl);
        Assert.Equal(TimeSpan.FromHours(24), index.Options.ExpireAfter);
        Assert.Equal("createdAt_ttl", index.Options.Name);
    }

    [Fact]
    public void BuildAssistantProcessingIndex_ShouldBeUniquePerUserOnlyForQuestionsInProgress()
    {
        // Act
        var index = MongoContext.BuildAssistantProcessingIndex();
        var renderArgs = new RenderArgs<MoneyManager.Domain.Entities.AssistantMessage>(
            MongoDB.Bson.Serialization.BsonSerializer.LookupSerializer<MoneyManager.Domain.Entities.AssistantMessage>(),
            MongoDB.Bson.Serialization.BsonSerializer.SerializerRegistry);
        var keys = index.Keys.Render(renderArgs);
        var partialFilter = index.Options.PartialFilterExpression.Render(renderArgs);

        // Assert — só uma pergunta do usuário em andamento por vez; respostas e perguntas
        // concluídas ficam fora do índice
        Assert.True(index.Options.Unique);
        Assert.Equal(MongoContext.AssistantProcessingIndexName, index.Options.Name);
        Assert.Equal(new BsonDocument("userId", 1), keys);
        Assert.Equal(new BsonDocument { { "role", "User" }, { "status", "Processing" } }, partialFilter);
    }

    [Fact]
    public void BuildUserPresenceUserIdIndex_ShouldBeUniqueByUserId()
    {
        // Act
        var index = MongoContext.BuildUserPresenceUserIdIndex();
        var keys = index.Keys.Render(PresenceRenderArgs());

        // Assert — um documento de presença por usuário
        Assert.True(index.Options.Unique);
        Assert.Equal(MongoContext.UserPresenceUserIdIndexName, index.Options.Name);
        Assert.Equal(new BsonDocument("userId", 1), keys);
    }

    [Fact]
    public void BuildUserPresenceLastAccessIndex_ShouldIndexLastAccessAt()
    {
        // Act
        var index = MongoContext.BuildUserPresenceLastAccessIndex();
        var keys = index.Keys.Render(PresenceRenderArgs());

        // Assert
        Assert.Equal(new BsonDocument("lastAccessAt", 1), keys);
        Assert.NotEqual(true, index.Options?.Unique);
    }

    [Fact]
    public void BuildUserRefreshTokenIndex_ShouldIndexOnlyUsersWithRefreshToken()
    {
        // Act
        var index = MongoContext.BuildUserRefreshTokenIndex();
        var renderArgs = new RenderArgs<MoneyManager.Domain.Entities.User>(
            MongoDB.Bson.Serialization.BsonSerializer.LookupSerializer<MoneyManager.Domain.Entities.User>(),
            MongoDB.Bson.Serialization.BsonSerializer.SerializerRegistry);
        var keys = index.Keys.Render(renderArgs);
        var partialFilter = index.Options.PartialFilterExpression.Render(renderArgs);

        // Assert — usuários sem token (nunca logaram ou fizeram logout) ficam fora do índice
        Assert.Equal(MongoContext.UserRefreshTokenIndexName, index.Options.Name);
        Assert.Equal(new BsonDocument("refreshToken", 1), keys);
        Assert.Equal(new BsonDocument("refreshToken", new BsonDocument("$exists", true)), partialFilter);
        Assert.NotEqual(true, index.Options.Unique);
    }

    [Fact]
    public void BuildUserInactivityNoticeUserIdIndex_ShouldBeUniqueByUserId()
    {
        // Act
        var index = MongoContext.BuildUserInactivityNoticeUserIdIndex();
        var keys = index.Keys.Render(new RenderArgs<MoneyManager.Domain.Entities.UserInactivityNotice>(
            MongoDB.Bson.Serialization.BsonSerializer.LookupSerializer<MoneyManager.Domain.Entities.UserInactivityNotice>(),
            MongoDB.Bson.Serialization.BsonSerializer.SerializerRegistry));

        // Assert — um controle por usuário; a reserva perdida esbarra neste índice
        Assert.True(index.Options.Unique);
        Assert.Equal(MongoContext.UserInactivityNoticeUserIdIndexName, index.Options.Name);
        Assert.Equal(new BsonDocument("userId", 1), keys);
    }

    private static RenderArgs<MoneyManager.Domain.Entities.UserPresence> PresenceRenderArgs() =>
        new(
            MongoDB.Bson.Serialization.BsonSerializer.LookupSerializer<MoneyManager.Domain.Entities.UserPresence>(),
            MongoDB.Bson.Serialization.BsonSerializer.SerializerRegistry);

    [Fact]
    public void BuildAssistantPendingActionsTtlIndex_ShouldExpireOnlyPendingActionsAtExpiresAt()
    {
        // Act
        var index = MongoContext.BuildAssistantPendingActionsTtlIndex();
        var serializer = MongoDB.Bson.Serialization.BsonSerializer.LookupSerializer<MoneyManager.Domain.Entities.AssistantPendingAction>();
        var renderArgs = new RenderArgs<MoneyManager.Domain.Entities.AssistantPendingAction>(
            serializer, MongoDB.Bson.Serialization.BsonSerializer.SerializerRegistry);
        var keys = index.Keys.Render(renderArgs);
        var partialFilter = index.Options.PartialFilterExpression.Render(renderArgs);

        // Assert — vence no próprio expiresAt; confirmadas e canceladas ficam para o histórico
        Assert.Equal(MongoContext.AssistantPendingActionsTtlIndexName, index.Options.Name);
        Assert.Equal(TimeSpan.Zero, index.Options.ExpireAfter);
        Assert.Equal(new BsonDocument("expiresAt", 1), keys);
        Assert.Equal(new BsonDocument("status", "Pending"), partialFilter);
    }

    [Fact]
    public void BuildEmailOutboxTtlIndex_ShouldExpireItems30DaysAfterCreation()
    {
        // Act
        var index = MongoContext.BuildEmailOutboxTtlIndex();
        var keys = index.Keys.Render(EmailOutboxRenderArgs());

        // Assert
        Assert.Equal(TimeSpan.FromDays(30), MongoContext.EmailOutboxTtl);
        Assert.Equal(TimeSpan.FromDays(30), index.Options.ExpireAfter);
        Assert.Equal("createdAt_ttl", index.Options.Name);
        Assert.Equal(new BsonDocument("createdAt", 1), keys);
    }

    [Fact]
    public void BuildEmailOutboxClaimIndex_ShouldCoverStatusAndNextAttempt()
    {
        // Act
        var keys = MongoContext.BuildEmailOutboxClaimIndex().Keys.Render(EmailOutboxRenderArgs());

        // Assert
        Assert.Equal(new BsonDocument { { "status", 1 }, { "nextAttemptAt", 1 } }, keys);
    }

    [Fact]
    public void BuildEmailOutboxUserTypeIndex_ShouldCoverUserTypeAndCreation()
    {
        // Act
        var keys = MongoContext.BuildEmailOutboxUserTypeIndex().Keys.Render(EmailOutboxRenderArgs());

        // Assert
        Assert.Equal(new BsonDocument { { "userId", 1 }, { "type", 1 }, { "createdAt", -1 } }, keys);
    }

    [Fact]
    public void BuildUserTokenTtlIndex_ShouldExpireTokensSevenDaysAfterExpiresAt()
    {
        // Act
        var index = MongoContext.BuildUserTokenTtlIndex();
        var keys = index.Keys.Render(UserTokenRenderArgs());

        // Assert — o link vencido ainda é reconhecido como vencido por 7 dias
        Assert.Equal(TimeSpan.FromDays(7), MongoContext.UserTokenRetentionAfterExpiry);
        Assert.Equal(TimeSpan.FromDays(7), index.Options.ExpireAfter);
        Assert.Equal("expiresAt_ttl", index.Options.Name);
        Assert.Equal(new BsonDocument("expiresAt", 1), keys);
    }

    [Fact]
    public void BuildUserTokenHashIndex_ShouldBeUniqueOnTheHash()
    {
        // Act
        var index = MongoContext.BuildUserTokenHashIndex();

        // Assert
        Assert.True(index.Options.Unique);
        Assert.Equal("tokenHash_unique", index.Options.Name);
        Assert.Equal(new BsonDocument("tokenHash", 1), index.Keys.Render(UserTokenRenderArgs()));
    }

    [Fact]
    public void BuildUserTokenUserPurposeIndex_ShouldCoverUserAndPurpose()
    {
        // Act
        var keys = MongoContext.BuildUserTokenUserPurposeIndex().Keys.Render(UserTokenRenderArgs());

        // Assert
        Assert.Equal(new BsonDocument { { "userId", 1 }, { "purpose", 1 } }, keys);
    }

    private static RenderArgs<MoneyManager.Domain.Entities.UserToken> UserTokenRenderArgs() =>
        new(
            MongoDB.Bson.Serialization.BsonSerializer.LookupSerializer<MoneyManager.Domain.Entities.UserToken>(),
            MongoDB.Bson.Serialization.BsonSerializer.SerializerRegistry);

    private static RenderArgs<MoneyManager.Domain.Entities.EmailOutboxItem> EmailOutboxRenderArgs() =>
        new(
            MongoDB.Bson.Serialization.BsonSerializer.LookupSerializer<MoneyManager.Domain.Entities.EmailOutboxItem>(),
            MongoDB.Bson.Serialization.BsonSerializer.SerializerRegistry);

    [Fact]
    public void BuildInactiveAccountDeletionActiveRequestIndex_ShouldBeUniquePerUserOnlyForActiveRequests()
    {
        // Act
        var index = MongoContext.BuildInactiveAccountDeletionActiveRequestIndex();
        var keys = index.Keys.Render(DeletionRequestRenderArgs());
        var partialFilter = index.Options.PartialFilterExpression.Render(DeletionRequestRenderArgs());

        // Assert — no máximo um pedido Pending/Processing por usuário; finalizados ficam fora do índice
        Assert.True(index.Options.Unique);
        Assert.Equal(MongoContext.InactiveAccountDeletionActiveRequestIndexName, index.Options.Name);
        Assert.Equal(new BsonDocument("userId", 1), keys);
        Assert.Equal(new BsonDocument("isActive", true), partialFilter);
    }

    [Fact]
    public void BuildInactiveAccountDeletionClaimAndUserIndexes_ShouldCoverTheClaimAndTheUserHistory()
    {
        // Act
        var claimKeys = MongoContext.BuildInactiveAccountDeletionClaimIndex().Keys.Render(DeletionRequestRenderArgs());
        var userKeys = MongoContext.BuildInactiveAccountDeletionUserIndex().Keys.Render(DeletionRequestRenderArgs());

        // Assert
        Assert.Equal(new BsonDocument { { "status", 1 }, { "requestedAt", 1 } }, claimKeys);
        Assert.Equal(new BsonDocument { { "userId", 1 }, { "requestedAt", -1 } }, userKeys);
    }

    private static RenderArgs<MoneyManager.Domain.Entities.InactiveAccountDeletionRequest> DeletionRequestRenderArgs() =>
        new(
            MongoDB.Bson.Serialization.BsonSerializer.LookupSerializer<MoneyManager.Domain.Entities.InactiveAccountDeletionRequest>(),
            MongoDB.Bson.Serialization.BsonSerializer.SerializerRegistry);
}
