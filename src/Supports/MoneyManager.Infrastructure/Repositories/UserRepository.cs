using MongoDB.Driver;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Interfaces;
using MoneyManager.Infrastructure.Data;

namespace MoneyManager.Infrastructure.Repositories;

public class UserRepository : Repository<User>, IUserRepository
{
    public UserRepository(MongoContext context) : base(context, "users")
    {
    }

    public async Task<User?> GetByEmailAsync(string email)
    {
        var filter = Builders<User>.Filter.Eq(u => u.Email, email);
        return await Collection.Find(filter).FirstOrDefaultAsync();
    }

    public async Task<User?> GetByRefreshTokenAsync(string refreshToken)
    {
        return await Collection.Find(BuildRefreshTokenFilter(refreshToken)).FirstOrDefaultAsync();
    }

    /// <summary>Filtro pelo refresh token, atendido pelo índice parcial em <c>refreshToken</c>.</summary>
    public static FilterDefinition<User> BuildRefreshTokenFilter(string refreshToken) =>
        Builders<User>.Filter.Eq(u => u.RefreshToken, refreshToken);

    public async Task<bool> MarkEmailConfirmedAsync(string userId, string email, DateTime confirmedAtUtc)
    {
        var result = await Collection.UpdateOneAsync(
            BuildEmailConfirmationFilter(userId, email),
            BuildEmailConfirmedUpdate(confirmedAtUtc));
        return result.MatchedCount > 0;
    }

    /// <summary>
    /// O usuário, só se o e-mail da conta ainda for o do token: uma troca de e-mail entre a leitura e
    /// a gravação não deixa o endereço novo confirmado pelo link do antigo.
    /// </summary>
    public static FilterDefinition<User> BuildEmailConfirmationFilter(string userId, string email) =>
        Builders<User>.Filter.Eq(u => u.Id, userId) & Builders<User>.Filter.Eq(u => u.Email, email);

    /// <summary>Confirmação: só a data de confirmação e a de atualização, sem regravar o usuário inteiro.</summary>
    public static UpdateDefinition<User> BuildEmailConfirmedUpdate(DateTime confirmedAtUtc) =>
        Builders<User>.Update
            .Set(u => u.EmailConfirmedAt, confirmedAtUtc)
            .Set(u => u.UpdatedAt, confirmedAtUtc);

    public async Task<IEnumerable<User>> GetPagedAsync(int skip, int take)
    {
        var filter = Builders<User>.Filter.Eq(u => u.IsDeleted, false);

        return await Collection.Find(filter)
            .SortByDescending(u => u.CreatedAt)
            .Skip(skip)
            .Limit(take)
            .ToListAsync();
    }

    public async Task<IReadOnlyList<string>> GetAllIdsAsync()
    {
        var documents = await Collection.Find(Builders<User>.Filter.Empty)
            .Project(Builders<User>.Projection.Include("_id"))
            .ToListAsync();

        // O _id é ObjectId no banco; nas demais coleções o userId é guardado como texto
        return documents.Select(d => d["_id"].ToString()!).ToList();
    }
}
