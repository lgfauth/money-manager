using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Infrastructure.Repositories;
using Xunit;

namespace MoneyManager.Tests.Infrastructure.Repositories;

public class UserTokenRepositoryTests
{
    private const string Id = "6650a1b2c3d4e5f6a7b8c9d0";
    private const string UserId = "6650a1b2c3d4e5f6a7b8c9d1";
    private static readonly DateTime Now = new(2026, 12, 7, 15, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void CollectionName_ShouldBeUserTokens()
    {
        Assert.Equal("user_tokens", UserTokenRepository.CollectionName);
    }

    [Fact]
    public void Serialization_ShouldStorePurposeAsTextAndOmitEmptyDates()
    {
        // Arrange
        var token = new UserToken
        {
            Id = Id,
            UserId = UserId,
            Purpose = UserTokenPurpose.EmailConfirmation,
            TokenHash = "abc123",
            Email = "ana@exemplo.com",
            ExpiresAt = Now,
            CreatedAt = Now,
        };

        // Act
        var document = token.ToBsonDocument();

        // Assert
        Assert.Equal("EmailConfirmation", document["purpose"].AsString);
        Assert.Equal("abc123", document["tokenHash"].AsString);
        Assert.False(document.Contains("usedAt"));
        Assert.False(document.Contains("invalidatedAt"));
    }

    [Fact]
    public void BuildHashFilter_ShouldMatchTheHash()
    {
        Assert.Equal(new BsonDocument("tokenHash", "abc123"), Render(UserTokenRepository.BuildHashFilter("abc123")));
    }

    [Fact]
    public void BuildConsumableFilter_ShouldRequireUnusedNotInvalidatedAndNotExpired()
    {
        // Act
        var filter = Render(UserTokenRepository.BuildConsumableFilter(Id, Now));

        // Assert
        Assert.Equal(new BsonDocument
        {
            { "_id", ObjectId.Parse(Id) },
            { "usedAt", BsonNull.Value },
            { "invalidatedAt", BsonNull.Value },
            { "expiresAt", new BsonDocument("$gt", Now) },
        }, filter);
    }

    [Fact]
    public void BuildConsumeUpdate_ShouldOnlySetUsedAt()
    {
        Assert.Equal(
            new BsonDocument("$set", new BsonDocument("usedAt", Now)),
            Render(UserTokenRepository.BuildConsumeUpdate(Now)));
    }

    [Fact]
    public void BuildActiveFilter_ShouldMatchUnusedAndNotInvalidatedTokensOfUserAndPurpose()
    {
        // Act
        var filter = Render(UserTokenRepository.BuildActiveFilter(UserId, UserTokenPurpose.PasswordReset));

        // Assert
        Assert.Equal(new BsonDocument
        {
            { "userId", UserId },
            { "purpose", "PasswordReset" },
            { "usedAt", BsonNull.Value },
            { "invalidatedAt", BsonNull.Value },
        }, filter);
    }

    [Fact]
    public void BuildInvalidateUpdate_ShouldOnlySetInvalidatedAt()
    {
        Assert.Equal(
            new BsonDocument("$set", new BsonDocument("invalidatedAt", Now)),
            Render(UserTokenRepository.BuildInvalidateUpdate(Now)));
    }

    private static RenderArgs<UserToken> RenderArgs() =>
        new(BsonSerializer.LookupSerializer<UserToken>(), BsonSerializer.SerializerRegistry);

    private static BsonDocument Render(FilterDefinition<UserToken> filter) => filter.Render(RenderArgs());

    private static BsonDocument Render(UpdateDefinition<UserToken> update) => update.Render(RenderArgs()).AsBsonDocument;
}
