using MongoDB.Driver;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Interfaces;
using MoneyManager.Infrastructure.Data;

namespace MoneyManager.Infrastructure.Repositories;

public class AccountStatementImportRepository : Repository<AccountStatementImport>, IAccountStatementImportRepository
{
    public const string CollectionName = "account_statement_imports";

    private static readonly FilterDefinitionBuilder<AccountStatementImport> F = Builders<AccountStatementImport>.Filter;

    public AccountStatementImportRepository(MongoContext context)
        : base(context, CollectionName)
    {
    }

    public async Task<AccountStatementImport?> GetByIdForUserAsync(string userId, string importId)
    {
        if (!MongoDB.Bson.ObjectId.TryParse(importId, out _))
            return null;

        var filter = F.And(
            F.Eq(i => i.Id, importId),
            F.Eq(i => i.UserId, userId),
            F.Eq(i => i.IsDeleted, false));

        return await Collection.Find(filter).FirstOrDefaultAsync();
    }

    public async Task<IEnumerable<AccountStatementImport>> GetRecentByUserAsync(string userId, int limit)
    {
        var filter = F.And(
            F.Eq(i => i.UserId, userId),
            F.Eq(i => i.IsDeleted, false));

        return await Collection.Find(filter)
            .SortByDescending(i => i.CreatedAt)
            .Limit(limit)
            .ToListAsync();
    }

    public async Task<AccountStatementImport?> GetActiveByAccountAsync(string userId, string accountId)
    {
        var filter = F.And(
            F.Eq(i => i.UserId, userId),
            F.Eq(i => i.AccountId, accountId),
            F.In(i => i.Status, [StatementImportStatus.Queued, StatementImportStatus.Processing]),
            F.Eq(i => i.IsDeleted, false));

        return await Collection.Find(filter).FirstOrDefaultAsync();
    }

    public async Task<IEnumerable<AccountStatementImport>> GetConfirmedOverlappingAsync(
        string userId, string accountId, DateTime periodStart, DateTime periodEnd)
    {
        return await Collection.Find(BuildConfirmedOverlappingFilter(userId, accountId, periodStart, periodEnd))
            .SortByDescending(i => i.ConfirmedAt)
            .ToListAsync();
    }

    /// <summary>
    /// Filtro das importações confirmadas da conta cujo período [início, fim] cruza o informado
    /// (início ≤ fim informado e fim ≥ início informado). Importações sem período lido ficam de fora.
    /// </summary>
    public static FilterDefinition<AccountStatementImport> BuildConfirmedOverlappingFilter(
        string userId, string accountId, DateTime periodStart, DateTime periodEnd) =>
        F.And(
            F.Eq(i => i.UserId, userId),
            F.Eq(i => i.AccountId, accountId),
            F.Eq(i => i.Status, StatementImportStatus.Confirmed),
            F.Eq(i => i.IsDeleted, false),
            F.Lte(i => i.Statement!.PeriodStart, periodEnd.Date),
            F.Gte(i => i.Statement!.PeriodEnd, periodStart.Date));

    public async Task<bool> TryStartConfirmingAsync(string userId, string importId, int expectedVersion, DateTime nowUtc)
    {
        if (!MongoDB.Bson.ObjectId.TryParse(importId, out _))
            return false;

        var update = Builders<AccountStatementImport>.Update
            .Set(i => i.Status, StatementImportStatus.Confirming)
            .Set(i => i.UpdatedAt, nowUtc)
            .Inc(i => i.Version, 1);

        var result = await Collection.UpdateOneAsync(BuildStartConfirmingFilter(userId, importId, expectedVersion), update);
        return result.ModifiedCount == 1;
    }

    /// <summary>
    /// Filtro da troca para <c>Confirming</c>: a importação do usuário, não excluída, em <c>AwaitingReview</c> e
    /// na versão lida pela confirmação.
    /// </summary>
    public static FilterDefinition<AccountStatementImport> BuildStartConfirmingFilter(
        string userId, string importId, int expectedVersion) =>
        F.And(
            F.Eq(i => i.Id, importId),
            F.Eq(i => i.UserId, userId),
            F.Eq(i => i.IsDeleted, false),
            F.Eq(i => i.Status, StatementImportStatus.AwaitingReview),
            F.Eq(i => i.Version, expectedVersion));

    public async Task<AccountStatementImport?> ClaimNextQueuedAsync(DateTime nowUtc)
    {
        var filter = F.And(
            F.Eq(i => i.Status, StatementImportStatus.Queued),
            F.Eq(i => i.IsDeleted, false));

        var update = Builders<AccountStatementImport>.Update
            .Set(i => i.Status, StatementImportStatus.Processing)
            .Set(i => i.ProcessingStartedAt, nowUtc)
            .Set(i => i.UpdatedAt, nowUtc)
            .Inc(i => i.Version, 1);

        var options = new FindOneAndUpdateOptions<AccountStatementImport>
        {
            Sort = Builders<AccountStatementImport>.Sort.Ascending(i => i.CreatedAt),
            ReturnDocument = ReturnDocument.After
        };

        return await Collection.FindOneAndUpdateAsync(filter, update, options);
    }

    public async Task<bool> AnyQueuedAsync()
    {
        var filter = F.And(
            F.Eq(i => i.Status, StatementImportStatus.Queued),
            F.Eq(i => i.IsDeleted, false));

        return await Collection.Find(filter).Limit(1).AnyAsync();
    }

    public async Task<IEnumerable<AccountStatementImport>> GetStuckProcessingAsync(DateTime startedBeforeUtc)
    {
        var filter = F.And(
            F.Eq(i => i.Status, StatementImportStatus.Processing),
            F.Lt(i => i.ProcessingStartedAt, startedBeforeUtc),
            F.Eq(i => i.IsDeleted, false));

        return await Collection.Find(filter).ToListAsync();
    }

    public async Task<IEnumerable<AccountStatementImport>> GetQueuedCreatedBeforeAsync(DateTime createdBeforeUtc)
    {
        var filter = F.And(
            F.Eq(i => i.Status, StatementImportStatus.Queued),
            F.Lt(i => i.CreatedAt, createdBeforeUtc),
            F.Eq(i => i.IsDeleted, false));

        return await Collection.Find(filter).ToListAsync();
    }
}
