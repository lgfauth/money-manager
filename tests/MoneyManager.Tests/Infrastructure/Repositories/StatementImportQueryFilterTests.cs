using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;
using MoneyManager.Domain.Entities;
using MoneyManager.Infrastructure.Repositories;
using Xunit;

namespace MoneyManager.Tests.Infrastructure.Repositories;

public class StatementImportQueryFilterTests
{
    [Fact]
    public void BuildAccountInPeriodFilter_ShouldIncludeOutgoingAndIncomingTransfersWithinInclusiveDays()
    {
        // Arrange
        var from = new DateTime(2026, 9, 1, 15, 30, 0, DateTimeKind.Utc);
        var to = new DateTime(2026, 11, 30, 8, 0, 0, DateTimeKind.Utc);

        // Act
        var filter = Render(TransactionRepository.BuildAccountInPeriodFilter("user-1", "account-1", from, to));

        // Assert — conta de origem ou de destino (transferência recebida), sem excluídas, dias inteiros
        var json = filter.ToJson();
        Assert.Equal("user-1", filter["userId"].AsString);
        Assert.False(filter["isDeleted"].AsBoolean);
        Assert.Contains("\"accountId\" : \"account-1\"", json);
        Assert.Contains("\"toAccountId\" : \"account-1\"", json);
        Assert.Equal(new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc), filter["date"]["$gte"].ToUniversalTime());
        Assert.Equal(new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc), filter["date"]["$lt"].ToUniversalTime());
    }

    [Fact]
    public void BuildAccountInPeriodFilter_WithoutEndDate_ShouldHaveNoUpperBound()
    {
        // Act
        var filter = Render(TransactionRepository.BuildAccountInPeriodFilter(
            "user-1", "account-1", new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc), null));

        // Assert
        Assert.True(filter["date"].AsBsonDocument.Contains("$gte"));
        Assert.False(filter["date"].AsBsonDocument.Contains("$lt"));
    }

    [Fact]
    public void BuildStartConfirmingFilter_ShouldRequireUserReviewStatusAndReadVersion()
    {
        // Arrange
        const string importId = "64b7f0c2a1b2c3d4e5f60799";

        // Act
        var filter = Render(AccountStatementImportRepository.BuildStartConfirmingFilter("user-1", importId, 4));

        // Assert — só a importação do usuário, em revisão e na versão lida troca para Confirming
        Assert.Equal(ObjectId.Parse(importId), filter["_id"].AsObjectId);
        Assert.Equal("user-1", filter["userId"].AsString);
        Assert.False(filter["isDeleted"].AsBoolean);
        Assert.Equal("AwaitingReview", filter["status"].AsString);
        Assert.Equal(4, filter["version"].AsInt32);
    }

    [Fact]
    public void BuildConfirmedOverlappingFilter_ShouldMatchConfirmedImportsCrossingThePeriod()
    {
        // Arrange
        var start = new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc);
        var end = new DateTime(2026, 11, 30, 0, 0, 0, DateTimeKind.Utc);

        // Act
        var filter = Render(AccountStatementImportRepository.BuildConfirmedOverlappingFilter("user-1", "account-1", start, end));

        // Assert — início ≤ fim informado e fim ≥ início informado
        Assert.Equal("user-1", filter["userId"].AsString);
        Assert.Equal("account-1", filter["accountId"].AsString);
        Assert.Equal("Confirmed", filter["status"].AsString);
        Assert.False(filter["isDeleted"].AsBoolean);
        Assert.Equal(end, filter["statement.periodStart"]["$lte"].ToUniversalTime());
        Assert.Equal(start, filter["statement.periodEnd"]["$gte"].ToUniversalTime());
    }

    private static BsonDocument Render<T>(FilterDefinition<T> filter) =>
        filter.Render(new RenderArgs<T>(BsonSerializer.LookupSerializer<T>(), BsonSerializer.SerializerRegistry));
}
