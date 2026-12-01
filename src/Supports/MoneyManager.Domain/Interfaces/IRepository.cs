using MoneyManager.Domain.Entities;

namespace MoneyManager.Domain.Interfaces;

public interface IRepository<T> where T : class
{
    Task<T?> GetByIdAsync(string id);
    Task<IEnumerable<T>> GetAllAsync();
    Task<IEnumerable<T>> GetByUserIdAsync(string userId);
    Task DeleteManyByUserIdAsync(string userId);
    Task<long> CountByUserIdAsync(string userId);
    // Identificadores de usuário distintos presentes na coleção (só texto não vazio)
    Task<IReadOnlyList<string>> GetDistinctUserIdsAsync();
    // Apaga fisicamente os documentos desses usuários e devolve a quantidade apagada
    Task<long> DeleteManyByUserIdsAsync(IEnumerable<string> userIds);
    Task<T> AddAsync(T entity);
    Task<T> UpdateAsync(T entity);
    Task DeleteAsync(string id);
}
