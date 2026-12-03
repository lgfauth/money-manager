using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;

namespace MoneyManager.Application.Services;

/// <summary>
/// Regras puras de comparação dos lançamentos do extrato com as transações da conta: fingerprint de
/// reimportação e correspondência um-para-um em ordem de força — já importada (fingerprint), já cadastrada
/// (mesmo valor, direção, data e descrição semelhante) e possível duplicada (mesmo valor e direção, data a até
/// 1 dia ou descrição diferente). Cada transação existente "consome" no máximo um item.
/// </summary>
internal static class StatementImportMatcher
{
    /// <summary>Distância máxima, em dias, para "possível duplicada".</summary>
    public const int DateToleranceDays = 1;

    internal static readonly StatementImportWarningCode[] MatchCodes =
    [
        StatementImportWarningCode.AlreadyImported,
        StatementImportWarningCode.AlreadyRegistered,
        StatementImportWarningCode.PossibleDuplicate
    ];

    /// <summary>
    /// Direção da transação existente na conta do extrato, com o mesmo efeito no saldo do
    /// <c>TransactionService</c>: receita da conta é crédito; transferência que entra (<c>ToAccountId</c>) é
    /// crédito; transferência que sai e os demais tipos da conta são débito. Null quando não movimenta a conta.
    /// </summary>
    public static TransactionType? DirectionFor(Transaction transaction, string accountId)
    {
        if (transaction.AccountId == accountId && transaction.ToAccountId == accountId)
            return null;

        if (transaction.AccountId == accountId)
            return transaction.Type == TransactionType.Income ? TransactionType.Income : TransactionType.Expense;

        if (transaction.ToAccountId == accountId && transaction.Type == TransactionType.Transfer)
            return TransactionType.Income;

        return null;
    }

    /// <summary>Efeito da transação no saldo da conta (crédito positivo, débito negativo; zero se não a movimenta).</summary>
    public static decimal BalanceEffect(Transaction transaction, string accountId) =>
        DirectionFor(transaction, accountId) switch
        {
            TransactionType.Income => transaction.Amount,
            TransactionType.Expense => -transaction.Amount,
            _ => 0m
        };

    /// <summary>
    /// Fingerprint de cada item ainda sem fingerprint: com FITID, hash de conta + FITID (o mesmo lançamento em
    /// outro arquivo do mesmo banco gera o mesmo valor); sem FITID, hash de conta + data + valor + direção +
    /// descrição normalizada + ordinal entre itens idênticos. Itens que já têm fingerprint (confirmação) não mudam.
    /// </summary>
    public static void AssignFingerprints(string accountId, IEnumerable<StatementImportItem> items)
    {
        var ordinals = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var item in items)
        {
            string key;
            if (!string.IsNullOrWhiteSpace(item.BankTransactionId))
            {
                key = $"{accountId}|fitid|{item.BankTransactionId.Trim()}";
            }
            else
            {
                var baseKey = string.Join('|',
                    accountId,
                    item.Date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "",
                    item.Amount.ToString("0.00", CultureInfo.InvariantCulture),
                    item.Type,
                    StatementImportText.NormalizeDescription(item.Description));

                ordinals.TryGetValue(baseKey, out var ordinal);
                ordinals[baseKey] = ordinal + 1;
                key = $"{baseKey}|{ordinal}";
            }

            if (item.Fingerprint is null)
                item.Fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))).ToLowerInvariant();
        }
    }

    /// <summary>
    /// Classifica os itens contra as transações existentes (candidatas do período e as com fingerprint dos itens).
    /// Limpa a classificação anterior, então pode ser reaplicado na confirmação sem acumular alertas.
    /// Itens sem data ou com valor ≤ 0 ficam como novos (as regras de item os bloqueiam).
    /// </summary>
    public static void Apply(
        string accountId,
        IReadOnlyList<StatementImportItem> items,
        IEnumerable<Transaction> existing)
    {
        foreach (var item in items)
        {
            item.Warnings.RemoveAll(c => MatchCodes.Contains(c));
            item.MatchStatus = StatementImportMatchStatus.New;
            item.MatchedTransaction = null;
        }

        var transactions = existing
            .Where(t => !t.IsDeleted && DirectionFor(t, accountId) is not null)
            .GroupBy(t => t.Id, StringComparer.Ordinal)
            .Select(g => g.First())
            .ToList();

        var candidates = items
            .Where(i => i.Date is not null && i.Amount > 0
                        && i.Type is TransactionType.Income or TransactionType.Expense)
            .ToList();
        var consumed = new HashSet<string>(StringComparer.Ordinal);

        // a) Já importada: fingerprint gravado numa transação da conta
        var byFingerprint = transactions
            .Where(t => !string.IsNullOrEmpty(t.ImportFingerprint) && t.AccountId == accountId)
            .GroupBy(t => t.ImportFingerprint!, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);

        foreach (var item in candidates.ToList())
        {
            if (item.Fingerprint is null || !byFingerprint.TryGetValue(item.Fingerprint, out var matches))
                continue;

            var match = matches.FirstOrDefault(t => !consumed.Contains(t.Id));
            if (match is null)
                continue;

            Mark(item, match, StatementImportMatchStatus.AlreadyImported, StatementImportWarningCode.AlreadyImported);
            consumed.Add(match.Id);
            candidates.Remove(item);
        }

        // b) Já cadastrada: mesmo valor, direção, data e descrição semelhante
        MatchOneToOne(accountId, candidates, transactions, consumed,
            (item, tx, days, lookAlike) => days == 0 && lookAlike,
            StatementImportMatchStatus.AlreadyRegistered, StatementImportWarningCode.AlreadyRegistered);

        // c) Possível duplicada: mesmo valor e direção, data a até 1 dia (descrição qualquer)
        MatchOneToOne(accountId, candidates, transactions, consumed,
            (item, tx, days, lookAlike) => days <= DateToleranceDays,
            StatementImportMatchStatus.PossibleDuplicate, StatementImportWarningCode.PossibleDuplicate);
    }

    private static void MatchOneToOne(
        string accountId,
        List<StatementImportItem> items,
        List<Transaction> transactions,
        HashSet<string> consumed,
        Func<StatementImportItem, Transaction, int, bool, bool> isMatch,
        StatementImportMatchStatus status,
        StatementImportWarningCode code)
    {
        var order = items.Select((item, index) => (item, index)).ToDictionary(p => p.item, p => p.index);

        var pairs = (
            from item in items
            from tx in transactions
            where !consumed.Contains(tx.Id)
                  && tx.Amount == item.Amount
                  && DirectionFor(tx, accountId) == item.Type
            let days = DaysApart(item.Date!.Value, tx.Date)
            where days <= DateToleranceDays
            let lookAlike = StatementImportText.LookAlike(item.Description, tx.Description)
            where isMatch(item, tx, days, lookAlike)
            select new { Item = item, Tx = tx, Days = days, LookAlike = lookAlike })
            // Pares mais fortes primeiro: descrição parecida, data mais próxima, ordem do extrato
            .OrderBy(p => p.LookAlike ? 0 : 1)
            .ThenBy(p => p.Days)
            .ThenBy(p => order[p.Item])
            .ThenBy(p => p.Tx.Date)
            .ThenBy(p => p.Tx.CreatedAt)
            .ToList();

        var matched = new HashSet<StatementImportItem>();
        foreach (var pair in pairs)
        {
            if (matched.Contains(pair.Item) || consumed.Contains(pair.Tx.Id))
                continue;

            Mark(pair.Item, pair.Tx, status, code);
            matched.Add(pair.Item);
            consumed.Add(pair.Tx.Id);
        }

        items.RemoveAll(matched.Contains);
    }

    private static void Mark(
        StatementImportItem item,
        Transaction transaction,
        StatementImportMatchStatus status,
        StatementImportWarningCode code)
    {
        item.MatchStatus = status;
        item.Warnings.Add(code);
        item.MatchedTransaction = new StatementImportMatchedTransaction
        {
            TransactionId = transaction.Id,
            Date = transaction.Date,
            Description = transaction.Description,
            Amount = transaction.Amount,
            Type = transaction.Type
        };
    }

    private static int DaysApart(DateTime a, DateTime b) => (int)Math.Abs((a.Date - b.Date).TotalDays);
}
