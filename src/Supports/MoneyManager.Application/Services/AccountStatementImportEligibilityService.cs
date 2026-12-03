using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Interfaces;

namespace MoneyManager.Application.Services;

/// <summary>
/// Regra única de elegibilidade para importação de extrato: só contas corrente, poupança e de investimento, não
/// excluídas, aceitam importação; contas sincronizadas pelo Open Finance são listadas, mas recusam a importação,
/// para que extrato e sync nunca escrevam sobre os mesmos lançamentos.
/// </summary>
public interface IAccountStatementImportEligibilityService
{
    /// <summary>Indica se a conta está vinculada a uma conexão Open Finance ativa (inclui status Error).</summary>
    Task<bool> IsSyncedByOpenFinanceAsync(string userId, string accountId);

    /// <summary>
    /// Contas do usuário dos tipos aceitos, não excluídas, com a indicação de sincronizada pelo Open Finance,
    /// em ordem de nome.
    /// </summary>
    Task<IReadOnlyList<StatementImportAccount>> GetAccountsAsync(string userId);
}

/// <summary>Conta de tipo aceito com a indicação de sincronizada (que impede a importação).</summary>
public sealed record StatementImportAccount(Account Account, bool IsSyncedByOpenFinance);

public class AccountStatementImportEligibilityService : IAccountStatementImportEligibilityService
{
    public const string SyncedAccountMessage =
        "Esta conta é sincronizada pelo Open Finance: as entradas e saídas são controladas pelo banco vinculado e não podem ser alteradas por extrato.";

    public const string UnsupportedAccountTypeMessage =
        "A importação de extrato está disponível só para contas corrente, poupança e de investimento.";

    private const string AccountEntityType = "Account";

    private static readonly HashSet<AccountType> SupportedTypes =
        [AccountType.Checking, AccountType.Savings, AccountType.Investment];

    private readonly IUnitOfWork _unitOfWork;

    public AccountStatementImportEligibilityService(IUnitOfWork unitOfWork)
    {
        _unitOfWork = unitOfWork;
    }

    /// <summary>Tipos de conta que aceitam importação de extrato (contas em dinheiro, não).</summary>
    public static bool IsSupportedType(AccountType type) => SupportedTypes.Contains(type);

    public async Task<bool> IsSyncedByOpenFinanceAsync(string userId, string accountId)
    {
        var synced = await GetSyncedAccountIdsAsync(userId);
        return synced.Contains(accountId);
    }

    public async Task<IReadOnlyList<StatementImportAccount>> GetAccountsAsync(string userId)
    {
        var accounts = await _unitOfWork.Accounts.GetByUserIdAsync(userId);
        var synced = await GetSyncedAccountIdsAsync(userId);

        return accounts
            .Where(a => a.UserId == userId && !a.IsDeleted && IsSupportedType(a.Type))
            .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(a => new StatementImportAccount(a, synced.Contains(a.Id)))
            .ToList();
    }

    private async Task<HashSet<string>> GetSyncedAccountIdsAsync(string userId)
    {
        // O repositório já descarta conexões excluídas; Disconnected não sincroniza mais
        var connections = await _unitOfWork.BankConnections.GetByUserIdAsync(userId);

        return connections
            .Where(c => c.UserId == userId && !c.IsDeleted && c.Status != BankConnectionStatus.Disconnected)
            .SelectMany(c => c.SelectedAccounts)
            .Where(a => string.Equals(a.MoneyManagerEntityType, AccountEntityType, StringComparison.Ordinal)
                        && !string.IsNullOrEmpty(a.MoneyManagerAccountId))
            .Select(a => a.MoneyManagerAccountId!)
            .ToHashSet(StringComparer.Ordinal);
    }
}
