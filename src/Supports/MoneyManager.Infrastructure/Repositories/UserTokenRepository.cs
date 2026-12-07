using MongoDB.Driver;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Interfaces;
using MoneyManager.Infrastructure.Data;

namespace MoneyManager.Infrastructure.Repositories;

/// <summary>
/// Tokens de uso único enviados por e-mail. O consumo é uma atualização condicional no próprio
/// MongoDB (não usado, não invalidado e não vencido), então duas requisições com o mesmo link nunca
/// consomem o token duas vezes.
/// </summary>
public class UserTokenRepository : Repository<UserToken>, IUserTokenRepository
{
    public const string CollectionName = "user_tokens";

    private static readonly FilterDefinitionBuilder<UserToken> F = Builders<UserToken>.Filter;
    private static readonly UpdateDefinitionBuilder<UserToken> U = Builders<UserToken>.Update;

    public UserTokenRepository(MongoContext context) : base(context, CollectionName)
    {
    }

    public async Task<UserToken?> GetByHashAsync(string tokenHash)
        => await Collection.Find(BuildHashFilter(tokenHash)).FirstOrDefaultAsync();

    public async Task<bool> TryConsumeAsync(string id, DateTime nowUtc)
    {
        var result = await Collection.UpdateOneAsync(BuildConsumableFilter(id, nowUtc), BuildConsumeUpdate(nowUtc));
        return result.ModifiedCount > 0;
    }

    public async Task<long> InvalidateActiveAsync(string userId, UserTokenPurpose purpose, DateTime nowUtc)
    {
        var result = await Collection.UpdateManyAsync(BuildActiveFilter(userId, purpose), BuildInvalidateUpdate(nowUtc));
        return result.ModifiedCount;
    }

    /// <summary>Token pelo hash (índice único em <c>tokenHash</c>).</summary>
    public static FilterDefinition<UserToken> BuildHashFilter(string tokenHash)
        => F.Eq(t => t.TokenHash, tokenHash);

    /// <summary>O token, só enquanto não usado, não invalidado e não vencido.</summary>
    public static FilterDefinition<UserToken> BuildConsumableFilter(string id, DateTime nowUtc)
        => F.Eq(t => t.Id, id)
            & F.Eq(t => t.UsedAt, null)
            & F.Eq(t => t.InvalidatedAt, null)
            & F.Gt(t => t.ExpiresAt, nowUtc);

    /// <summary>Consumo: registra o uso.</summary>
    public static UpdateDefinition<UserToken> BuildConsumeUpdate(DateTime nowUtc)
        => U.Set(t => t.UsedAt, nowUtc);

    /// <summary>Tokens do usuário com a finalidade ainda não usados nem invalidados.</summary>
    public static FilterDefinition<UserToken> BuildActiveFilter(string userId, UserTokenPurpose purpose)
        => F.Eq(t => t.UserId, userId)
            & F.Eq(t => t.Purpose, purpose)
            & F.Eq(t => t.UsedAt, null)
            & F.Eq(t => t.InvalidatedAt, null);

    /// <summary>Invalidação: o documento continua até o TTL, só deixa de valer.</summary>
    public static UpdateDefinition<UserToken> BuildInvalidateUpdate(DateTime nowUtc)
        => U.Set(t => t.InvalidatedAt, nowUtc);
}
