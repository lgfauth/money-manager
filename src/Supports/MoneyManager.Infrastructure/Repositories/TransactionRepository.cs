using MongoDB.Driver;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Interfaces;
using MoneyManager.Infrastructure.Data;

namespace MoneyManager.Infrastructure.Repositories;

public class TransactionRepository : Repository<Transaction>, ITransactionRepository
{
    public TransactionRepository(MongoContext context)
        : base(context, "transactions")
    {
    }

    public async Task<IEnumerable<Transaction>> GetByUserAndMonthAsync(string userId, int year, int month)
    {
        var startDate = new DateTime(year, month, 1, 0, 0, 0, DateTimeKind.Utc);
        var endDate = startDate.AddMonths(1);

        var filter = Builders<Transaction>.Filter.And(
            Builders<Transaction>.Filter.Eq(t => t.UserId, userId),
            Builders<Transaction>.Filter.Gte(t => t.Date, startDate),
            Builders<Transaction>.Filter.Lt(t => t.Date, endDate),
            Builders<Transaction>.Filter.Eq(t => t.IsDeleted, false)
        );

        return await Collection.Find(filter).ToListAsync();
    }

    // Retorna as transações a partir de uma data (inclusive), sem limite superior — usado pelos
    // relatórios, que precisam das transações posteriores ao período para reconstruir o saldo diário.
    public async Task<IEnumerable<Transaction>> GetByUserFromDateAsync(string userId, DateTime fromDate)
    {
        var filter = Builders<Transaction>.Filter.And(
            Builders<Transaction>.Filter.Eq(t => t.UserId, userId),
            Builders<Transaction>.Filter.Gte(t => t.Date, fromDate.Date),
            Builders<Transaction>.Filter.Eq(t => t.IsDeleted, false)
        );

        return await Collection.Find(filter).ToListAsync();
    }

    public async Task<Transaction?> GetByClientRequestIdAsync(string userId, string clientRequestId)
    {
        var filter = Builders<Transaction>.Filter.And(
            Builders<Transaction>.Filter.Eq(t => t.UserId, userId),
            Builders<Transaction>.Filter.Eq(t => t.ClientRequestId, clientRequestId),
            Builders<Transaction>.Filter.Eq(t => t.IsDeleted, false)
        );

        return await Collection.Find(filter).FirstOrDefaultAsync();
    }

    public async Task<(IEnumerable<Transaction> Items, int TotalCount)> GetPagedByUserAsync(
        string userId,
        int page,
        int pageSize,
        DateTime? startDate = null,
        DateTime? endDate = null,
        TransactionType? type = null,
        string? accountId = null,
        string? categoryId = null,
        string sortBy = "date_desc")
    {
        var filters = new List<FilterDefinition<Transaction>>
        {
            Builders<Transaction>.Filter.Eq(t => t.UserId, userId),
            Builders<Transaction>.Filter.Eq(t => t.IsDeleted, false)
        };

        if (startDate.HasValue)
            filters.Add(Builders<Transaction>.Filter.Gte(t => t.Date, startDate.Value.Date));

        if (endDate.HasValue)
            filters.Add(Builders<Transaction>.Filter.Lt(t => t.Date, endDate.Value.Date.AddDays(1)));

        if (type.HasValue)
            filters.Add(Builders<Transaction>.Filter.Eq(t => t.Type, type.Value));

        if (!string.IsNullOrEmpty(accountId))
            filters.Add(Builders<Transaction>.Filter.Eq(t => t.AccountId, accountId));

        if (!string.IsNullOrEmpty(categoryId))
            filters.Add(Builders<Transaction>.Filter.Eq(t => t.CategoryId, categoryId));

        var combinedFilter = Builders<Transaction>.Filter.And(filters);

        var sortDefinition = sortBy switch
        {
            "date_asc" => Builders<Transaction>.Sort.Ascending(t => t.Date),
            "amount_asc" => Builders<Transaction>.Sort.Ascending(t => t.Amount),
            "amount_desc" => Builders<Transaction>.Sort.Descending(t => t.Amount),
            _ => Builders<Transaction>.Sort.Descending(t => t.Date)
        };

        var totalCount = await Collection.CountDocumentsAsync(combinedFilter);

        var skip = (page - 1) * pageSize;
        var items = await Collection.Find(combinedFilter)
            .Sort(sortDefinition)
            .Skip(skip)
            .Limit(pageSize)
            .ToListAsync();

        return (items, (int)totalCount);
    }

    // Busca transação pelo ExternalId para deduplicação no upsert.
    public async Task<Transaction?> GetByExternalIdAsync(string userId, string externalId)
    {
        var filter = Builders<Transaction>.Filter.And(
            Builders<Transaction>.Filter.Eq(t => t.UserId, userId),
            Builders<Transaction>.Filter.Eq(t => t.ExternalId, externalId),
            Builders<Transaction>.Filter.Eq(t => t.IsDeleted, false));

        return await Collection.Find(filter).FirstOrDefaultAsync();
    }

    // Retorna transações com Source = "manual" (ou sem Source) — para CleanSlate.
    public async Task<IEnumerable<Transaction>> GetManualByUserIdAsync(string userId)
    {
        var filter = Builders<Transaction>.Filter.And(
            Builders<Transaction>.Filter.Eq(t => t.UserId, userId),
            Builders<Transaction>.Filter.Eq(t => t.IsDeleted, false),
            Builders<Transaction>.Filter.Or(
                Builders<Transaction>.Filter.Eq(t => t.Source, "manual"),
                Builders<Transaction>.Filter.Exists(t => t.Source, false)));

        return await Collection.Find(filter).ToListAsync();
    }

    // Retorna data do último lançamento manual — para cálculo do CutoffDate.
    public async Task<DateTime?> GetLastManualDateAsync(string userId)
    {
        var filter = Builders<Transaction>.Filter.And(
            Builders<Transaction>.Filter.Eq(t => t.UserId, userId),
            Builders<Transaction>.Filter.Eq(t => t.IsDeleted, false),
            Builders<Transaction>.Filter.Or(
                Builders<Transaction>.Filter.Eq(t => t.Source, "manual"),
                Builders<Transaction>.Filter.Exists(t => t.Source, false)));

        var last = await Collection.Find(filter)
            .SortByDescending(t => t.Date)
            .FirstOrDefaultAsync();

        return last?.Date;
    }

    public async Task<IEnumerable<Transaction>> GetByAccountInPeriodAsync(
        string userId, string accountId, DateTime fromDate, DateTime? toDate)
    {
        return await Collection.Find(BuildAccountInPeriodFilter(userId, accountId, fromDate, toDate)).ToListAsync();
    }

    /// <summary>
    /// Filtro das transações que movimentam a conta no período (dias inclusivos): as que saem dela
    /// (<c>AccountId</c>) e as transferências que entram nela (<c>ToAccountId</c>).
    /// </summary>
    public static FilterDefinition<Transaction> BuildAccountInPeriodFilter(
        string userId, string accountId, DateTime fromDate, DateTime? toDate)
    {
        var f = Builders<Transaction>.Filter;
        var filters = new List<FilterDefinition<Transaction>>
        {
            f.Eq(t => t.UserId, userId),
            f.Eq(t => t.IsDeleted, false),
            f.Or(
                f.Eq(t => t.AccountId, accountId),
                f.Eq(t => t.ToAccountId, accountId)),
            f.Gte(t => t.Date, fromDate.Date)
        };

        if (toDate.HasValue)
            filters.Add(f.Lt(t => t.Date, toDate.Value.Date.AddDays(1)));

        return f.And(filters);
    }

    public async Task<IEnumerable<Transaction>> GetByImportFingerprintsAsync(
        string userId, string accountId, IEnumerable<string> fingerprints)
    {
        var list = fingerprints.Where(fp => !string.IsNullOrEmpty(fp)).Distinct(StringComparer.Ordinal).ToList();
        if (list.Count == 0)
            return [];

        var filter = Builders<Transaction>.Filter.And(
            Builders<Transaction>.Filter.Eq(t => t.UserId, userId),
            Builders<Transaction>.Filter.Eq(t => t.AccountId, accountId),
            Builders<Transaction>.Filter.In(t => t.ImportFingerprint, list),
            Builders<Transaction>.Filter.Eq(t => t.IsDeleted, false));

        return await Collection.Find(filter).ToListAsync();
    }
}
