using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;
using MoneyManager.Domain.Entities;
using MoneyManager.Infrastructure.Repositories;
using Xunit;

namespace MoneyManager.Tests.Infrastructure.Repositories;

public class UserRepositoryTests
{
    [Fact]
    public void BuildRefreshTokenFilter_ShouldMatchOnlyTheGivenToken()
    {
        // Act
        var filter = UserRepository.BuildRefreshTokenFilter("token-de-renovacao")
            .Render(new RenderArgs<User>(BsonSerializer.LookupSerializer<User>(), BsonSerializer.SerializerRegistry));

        // Assert — consulta pontual pelo campo indexado, sem varrer os usuários
        Assert.Equal(new BsonDocument("refreshToken", "token-de-renovacao"), filter);
    }

    [Fact]
    public void BuildEmailConfirmationFilter_ShouldRequireTheEmailOfTheToken()
    {
        // Act
        var filter = UserRepository.BuildEmailConfirmationFilter("6650a1b2c3d4e5f6a7b8c9d0", "ana@exemplo.com")
            .Render(RenderArgs());

        // Assert — troca de e-mail no meio do caminho faz a confirmação não encontrar o usuário
        Assert.Equal(new BsonDocument
        {
            { "_id", ObjectId.Parse("6650a1b2c3d4e5f6a7b8c9d0") },
            { "email", "ana@exemplo.com" },
        }, filter);
    }

    [Fact]
    public void BuildEmailConfirmedUpdate_ShouldSetOnlyConfirmationAndUpdateDates()
    {
        // Arrange
        var now = new DateTime(2026, 12, 7, 15, 0, 0, DateTimeKind.Utc);

        // Act
        var update = UserRepository.BuildEmailConfirmedUpdate(now).Render(RenderArgs()).AsBsonDocument;

        // Assert
        Assert.Equal(
            new BsonDocument("$set", new BsonDocument { { "emailConfirmedAt", now }, { "updatedAt", now } }),
            update);
    }

    [Fact]
    public void Serialization_OfExistingUserWithoutConfirmationFields_ShouldOmitThem()
    {
        // Act
        var document = new User { Email = "ana@exemplo.com" }.ToBsonDocument();

        // Assert — usuários antigos continuam sem prazo nem confirmação
        Assert.False(document.Contains("emailConfirmedAt"));
        Assert.False(document.Contains("emailConfirmationDeadline"));
    }

    private static RenderArgs<User> RenderArgs() =>
        new(BsonSerializer.LookupSerializer<User>(), BsonSerializer.SerializerRegistry);
}
