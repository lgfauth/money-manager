using MongoDB.Driver;
using MoneyManager.Infrastructure.Data;
using MoneyManager.Infrastructure.Repositories;
using Xunit;

namespace MoneyManager.Tests.Infrastructure.Repositories;

public class AssistantMessageRepositoryTests
{
    [Fact]
    public void IsProcessingConflict_WithDuplicateKeyOnProcessingIndex_ShouldBeTrue()
    {
        // Arrange
        var message = $"E11000 duplicate key error collection: db.assistant_messages index: {MongoContext.AssistantProcessingIndexName} dup key: {{ userId: \"u1\" }}";

        // Act & Assert
        Assert.True(AssistantMessageRepository.IsProcessingConflict(ServerErrorCategory.DuplicateKey, message));
    }

    [Theory]
    [InlineData(ServerErrorCategory.DuplicateKey, "E11000 duplicate key error collection: db.assistant_messages index: _id_ dup key")]
    [InlineData(ServerErrorCategory.Uncategorized, "userId_processing_unique")]
    [InlineData(ServerErrorCategory.DuplicateKey, null)]
    public void IsProcessingConflict_WithOtherErrors_ShouldBeFalse(ServerErrorCategory category, string? message)
    {
        // Act & Assert
        Assert.False(AssistantMessageRepository.IsProcessingConflict(category, message));
    }
}
