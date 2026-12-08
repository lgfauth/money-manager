using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;
using MoneyManager.Domain.Entities;
using MoneyManager.Infrastructure.Repositories;
using Xunit;

namespace MoneyManager.Tests.Infrastructure.Repositories;

public class UserSettingsRepositoryTests
{
    private const string UserId = "6650a1b2c3d4e5f6a7b8c9d1";
    private static readonly DateTime Now = new(2026, 12, 7, 15, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void CollectionName_ShouldBeUserSettings()
    {
        Assert.Equal("user_settings", UserSettingsRepository.CollectionName);
    }

    [Fact]
    public void Serialization_ShouldStoreInactivityRemindersDisabledAt()
    {
        // Arrange
        var settings = new UserSettings { UserId = UserId, InactivityRemindersDisabledAt = Now };

        // Act
        var document = settings.ToBsonDocument();

        // Assert
        Assert.Equal(Now, document["inactivityRemindersDisabledAt"].ToUniversalTime());
    }

    [Fact]
    public void Deserialization_WithoutField_ShouldKeepRemindersEnabled()
    {
        // Arrange: documento gravado antes da preferência existir
        var document = new BsonDocument
        {
            { "_id", ObjectId.GenerateNewId() },
            { "userId", UserId },
            { "currency", "BRL" },
        };

        // Act
        var settings = BsonSerializer.Deserialize<UserSettings>(document);

        // Assert
        Assert.Null(settings.InactivityRemindersDisabledAt);
    }

    [Fact]
    public void BuildUserFilter_ShouldMatchTheUser()
    {
        Assert.Equal(new BsonDocument("userId", UserId), Render(UserSettingsRepository.BuildUserFilter(UserId)));
    }

    [Fact]
    public void BuildRemindersEnabledFilter_ShouldRequireEmptyDisabledAt()
    {
        // Act
        var filter = Render(UserSettingsRepository.BuildRemindersEnabledFilter(UserId));

        // Assert: { campo: null } também casa com documentos antigos sem o campo
        Assert.Equal(new BsonDocument
        {
            { "userId", UserId },
            { "inactivityRemindersDisabledAt", BsonNull.Value },
        }, filter);
    }

    [Fact]
    public void BuildInsertDefaultsUpdate_ShouldOnlySetDefaultsOnInsert()
    {
        // Act
        var update = Render(UserSettingsRepository.BuildInsertDefaultsUpdate(Now));

        // Assert: só $setOnInsert, com os padrões; a preferência é gravada à parte
        Assert.Equal(["$setOnInsert"], update.Names);
        var onInsert = update["$setOnInsert"].AsBsonDocument;
        Assert.Equal("BRL", onInsert["currency"].AsString);
        Assert.Equal("dd/MM/yyyy", onInsert["dateFormat"].AsString);
        Assert.Equal(1, onInsert["monthClosingDay"].AsInt32);
        Assert.Equal("auto", onInsert["theme"].AsString);
        Assert.Equal("#667eea", onInsert["primaryColor"].AsString);
        Assert.Equal(Now, onInsert["createdAt"].ToUniversalTime());
        Assert.False(onInsert.Contains("inactivityRemindersDisabledAt"));
        Assert.False(onInsert.Contains("userId"));
    }

    [Fact]
    public void BuildDisableRemindersUpdate_ShouldSetDisabledAtAndUpdatedAt()
    {
        Assert.Equal(
            new BsonDocument("$set", new BsonDocument
            {
                { "inactivityRemindersDisabledAt", Now },
                { "updatedAt", Now },
            }),
            Render(UserSettingsRepository.BuildDisableRemindersUpdate(Now)));
    }

    [Fact]
    public void BuildEnableRemindersUpdate_ShouldClearDisabledAt()
    {
        Assert.Equal(
            new BsonDocument("$set", new BsonDocument
            {
                { "inactivityRemindersDisabledAt", BsonNull.Value },
                { "updatedAt", Now },
            }),
            Render(UserSettingsRepository.BuildEnableRemindersUpdate(Now)));
    }

    private static RenderArgs<UserSettings> RenderArgs() =>
        new(BsonSerializer.LookupSerializer<UserSettings>(), BsonSerializer.SerializerRegistry);

    private static BsonDocument Render(FilterDefinition<UserSettings> filter) => filter.Render(RenderArgs());

    private static BsonDocument Render(UpdateDefinition<UserSettings> update) => update.Render(RenderArgs()).AsBsonDocument;
}
