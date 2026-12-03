using MoneyManager.Domain.Entities;

namespace MoneyManager.Domain.Interfaces;

public interface IAccountStatementImportFileRepository : IRepository<AccountStatementImportFile>
{
    Task AddManyAsync(IEnumerable<AccountStatementImportFile> files);

    /// <summary>Arquivos da importação, na ordem do upload.</summary>
    Task<IEnumerable<AccountStatementImportFile>> GetByImportAsync(string userId, string importId);

    Task<long> CountByImportAsync(string userId, string importId);

    /// <summary>Remove fisicamente os arquivos da importação.</summary>
    Task DeleteByImportAsync(string userId, string importId);
}
