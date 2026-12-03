using MongoDB.Driver;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Interfaces;
using MoneyManager.Infrastructure.Data;

namespace MoneyManager.Infrastructure.Repositories;

public class AccountStatementImportFileRepository : Repository<AccountStatementImportFile>, IAccountStatementImportFileRepository
{
    public const string CollectionName = "account_statement_import_files";

    private static readonly FilterDefinitionBuilder<AccountStatementImportFile> F = Builders<AccountStatementImportFile>.Filter;

    public AccountStatementImportFileRepository(MongoContext context)
        : base(context, CollectionName)
    {
    }

    public async Task AddManyAsync(IEnumerable<AccountStatementImportFile> files)
    {
        var list = files.ToList();
        if (list.Count == 0)
            return;

        await Collection.InsertManyAsync(list);
    }

    public async Task<IEnumerable<AccountStatementImportFile>> GetByImportAsync(string userId, string importId)
    {
        return await Collection.Find(ByImport(userId, importId))
            .SortBy(f => f.Order)
            .ToListAsync();
    }

    public async Task<long> CountByImportAsync(string userId, string importId)
    {
        return await Collection.CountDocumentsAsync(ByImport(userId, importId));
    }

    public async Task DeleteByImportAsync(string userId, string importId)
    {
        await Collection.DeleteManyAsync(ByImport(userId, importId));
    }

    private static FilterDefinition<AccountStatementImportFile> ByImport(string userId, string importId) =>
        F.And(
            F.Eq(f => f.UserId, userId),
            F.Eq(f => f.ImportId, importId));
}
