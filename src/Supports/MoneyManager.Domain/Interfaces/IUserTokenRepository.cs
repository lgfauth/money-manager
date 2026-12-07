using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;

namespace MoneyManager.Domain.Interfaces;

public interface IUserTokenRepository : IRepository<UserToken>
{
    /// <summary>Token pelo hash, em qualquer situação (usado, invalidado ou vencido).</summary>
    Task<UserToken?> GetByHashAsync(string tokenHash);

    /// <summary>
    /// Marca o token como usado numa única operação, só se ele ainda não foi usado nem invalidado e
    /// não venceu. Devolve <c>false</c> quando outra requisição o consumiu antes ou ele deixou de valer.
    /// </summary>
    Task<bool> TryConsumeAsync(string id, DateTime nowUtc);

    /// <summary>
    /// Invalida os tokens ainda não usados nem invalidados do usuário com a finalidade e devolve
    /// quantos foram invalidados.
    /// </summary>
    Task<long> InvalidateActiveAsync(string userId, UserTokenPurpose purpose, DateTime nowUtc);
}
