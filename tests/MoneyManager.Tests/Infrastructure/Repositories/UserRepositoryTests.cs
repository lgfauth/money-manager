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
}
