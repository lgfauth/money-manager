using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;

namespace MoneyManager.Domain.Interfaces;

public interface ITransactionRepository : IRepository<Transaction>
{
    Task<IEnumerable<Transaction>> GetByUserAndMonthAsync(string userId, int year, int month);
    Task<IEnumerable<Transaction>> GetByUserFromDateAsync(string userId, DateTime fromDate);
    Task<Transaction?> GetByClientRequestIdAsync(string userId, string clientRequestId);
    Task<(IEnumerable<Transaction> Items, int TotalCount)> GetPagedByUserAsync(
        string userId,
        int page,
        int pageSize,
        DateTime? startDate = null,
        DateTime? endDate = null,
        TransactionType? type = null,
        string? accountId = null,
        string? categoryId = null,
        string sortBy = "date_desc");

    Task<Transaction?> GetByExternalIdAsync(string userId, string externalId);
    Task<IEnumerable<Transaction>> GetManualByUserIdAsync(string userId);
    Task<DateTime?> GetLastManualDateAsync(string userId);

    /// <summary>
    /// Transações não excluídas que movimentam a conta entre <paramref name="fromDate"/> e <paramref name="toDate"/>
    /// (dias inclusivos; sem <paramref name="toDate"/>, sem limite superior): receitas, despesas e transferências
    /// que saem da conta (<c>AccountId</c>) e transferências que entram nela (<c>ToAccountId</c>).
    /// </summary>
    Task<IEnumerable<Transaction>> GetByAccountInPeriodAsync(string userId, string accountId, DateTime fromDate, DateTime? toDate);

    /// <summary>Transações não excluídas da conta com algum dos fingerprints de importação informados.</summary>
    Task<IEnumerable<Transaction>> GetByImportFingerprintsAsync(string userId, string accountId, IEnumerable<string> fingerprints);
}
