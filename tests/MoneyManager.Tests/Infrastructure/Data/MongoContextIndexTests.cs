using MongoDB.Bson;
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
    public void BuildAssistantProcessingIndex_ShouldBeUniquePerUserOnlyForQuestionsInProgress()
    {
        // Act
        var index = MongoContext.BuildAssistantProcessingIndex();
        var keys = index.Keys.Render(
            MongoDB.Bson.Serialization.BsonSerializer.LookupSerializer<MoneyManager.Domain.Entities.AssistantMessage>(),
            MongoDB.Bson.Serialization.BsonSerializer.SerializerRegistry);
        var partialFilter = index.Options.PartialFilterExpression.Render(
            MongoDB.Bson.Serialization.BsonSerializer.LookupSerializer<MoneyManager.Domain.Entities.AssistantMessage>(),
            MongoDB.Bson.Serialization.BsonSerializer.SerializerRegistry);

        // Assert — só uma pergunta do usuário em andamento por vez; respostas e perguntas
        // concluídas ficam fora do índice
        Assert.True(index.Options.Unique);
        Assert.Equal(MongoContext.AssistantProcessingIndexName, index.Options.Name);
        Assert.Equal(new BsonDocument("userId", 1), keys);
        Assert.Equal(new BsonDocument { { "role", "User" }, { "status", "Processing" } }, partialFilter);
    }
}
