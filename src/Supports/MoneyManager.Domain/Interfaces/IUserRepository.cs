using MoneyManager.Domain.Entities;

namespace MoneyManager.Domain.Interfaces;

public interface IUserRepository : IRepository<User>
{
    Task<User?> GetByEmailAsync(string email);

    // Usuário dono do refresh token, sem checar expiração nem exclusão (quem chama valida)
    Task<User?> GetByRefreshTokenAsync(string refreshToken);

    // Listagem paginada para o admin — todos os usuários ativos, com ou sem assinatura.
    Task<IEnumerable<User>> GetPagedAsync(int skip, int take);

    // Identificadores de todos os usuários existentes (inclusive com IsDeleted), só com o _id
    Task<IReadOnlyList<string>> GetAllIdsAsync();

    // Marca o e-mail como confirmado só se o e-mail da conta ainda for o informado; devolve se marcou
    Task<bool> MarkEmailConfirmedAsync(string userId, string email, DateTime confirmedAtUtc);
}
