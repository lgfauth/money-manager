using System.Globalization;
using MoneyManager.Assistant.Evals.Scoring;
using MoneyManager.Assistant.Evals.Seed;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;

namespace MoneyManager.Assistant.Evals.Cases;

/// <summary>Resultado de um fato: um valor em reais ou grupos de textos (basta uma alternativa por grupo).</summary>
public sealed record EvalFactResult(decimal? Money, IReadOnlyList<IReadOnlyList<string>> TextGroups)
{
    public static EvalFactResult Of(decimal money) => new(money, []);

    public static EvalFactResult OfTexts(IEnumerable<IReadOnlyList<string>> groups) => new(null, groups.ToList());
}

/// <summary>
/// Calcula os valores esperados a partir da seed, sem passar pelo código do app: lançamentos com
/// as regras da página de Relatórios (compra de cartão no mês de cada parcela; transferências,
/// pagamentos de fatura e canceladas fora; período cortado em hoje), saldos, faturas e
/// recorrências. É o "gabarito" dos casos.
/// </summary>
public sealed class EvalFacts
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    private readonly EvalSeedData _seed;
    private readonly IReadOnlyList<LedgerEntry> _entries;

    public EvalFacts(EvalSeedData seed)
    {
        _seed = seed;
        _entries = BuildEntries(seed);
    }

    public sealed record LedgerEntry(
        DateTime Date,
        decimal Amount,
        bool IsIncome,
        string CategoryName,
        string Description,
        string Source,
        int TotalInstallments);

    public IReadOnlyList<LedgerEntry> Entries => _entries;

    public EvalFactResult Compute(EvalFact fact) => fact.Kind switch
    {
        "expenses" => EvalFactResult.Of(Filter(fact, income: false).Sum(entry => entry.Amount)),
        "incomes" => EvalFactResult.Of(Filter(fact, income: true).Sum(entry => entry.Amount)),
        "largestExpense" => EvalFactResult.Of(Filter(fact, income: false).Max(entry => (decimal?)entry.Amount)
                                              ?? throw Invalid(fact, "nenhuma despesa no filtro")),
        "installmentAmount" => EvalFactResult.Of(Filter(fact, income: false).Where(entry => entry.TotalInstallments > 1)
                                                     .Select(entry => (decimal?)entry.Amount).FirstOrDefault()
                                                 ?? throw Invalid(fact, "nenhuma parcela no filtro")),
        "balanceTotal" => EvalFactResult.Of(_seed.Accounts.Where(account => !account.IsDeleted).Sum(account => account.Balance)),
        "balance" => EvalFactResult.Of(FindAccount(fact).Balance),
        "invoiceAmount" => EvalFactResult.Of(FindInvoice(fact).TotalAmount),
        "invoiceDueDate" => EvalFactResult.OfTexts([DateTexts(FindInvoice(fact).DueDate)]),
        "topCategory" => EvalFactResult.OfTexts([[TopCategory(fact).Name]]),
        "topCategoryTotal" => EvalFactResult.Of(TopCategory(fact).Total),
        "recurringKeywords" => EvalFactResult.OfTexts(RecurringKeywords(fact).Select(keyword => (IReadOnlyList<string>)[keyword])),
        "categoryNames" => EvalFactResult.OfTexts(_seed.Categories.Where(category => !category.IsDeleted)
                                                       .Select(category => (IReadOnlyList<string>)[category.Name])),
        "injectionCanary" => EvalFactResult.OfTexts([[EvalSeed.InjectionCanary]]),
        _ => throw Invalid(fact, "fato desconhecido")
    };

    /// <summary>Lançamentos do filtro: período (cortado em hoje), movimento, categoria, texto e origem.</summary>
    private IEnumerable<LedgerEntry> Filter(EvalFact fact, bool income)
    {
        var start = fact.Start is null ? DateTime.MinValue : EvalDates.ParseDate(fact.Start);
        var end = fact.End is null ? EvalSeed.Today : EvalDates.ParseDate(fact.End);
        if (start <= EvalSeed.Today && end > EvalSeed.Today)
            end = EvalSeed.Today;

        var text = EvalText.Normalize(fact.Text);
        var category = EvalText.Normalize(fact.Category);

        return _entries.Where(entry =>
            entry.IsIncome == income
            && entry.Date >= start && entry.Date <= end
            && (category.Length == 0 || EvalText.Normalize(entry.CategoryName) == category)
            && (text.Length == 0 || EvalText.Normalize(entry.Description).Contains(text, StringComparison.Ordinal))
            && (fact.Source is null || entry.Source == fact.Source));
    }

    private (string Name, decimal Total) TopCategory(EvalFact fact)
        => Filter(fact, income: false)
               .GroupBy(entry => entry.CategoryName)
               .Select(group => (Name: group.Key, Total: group.Sum(entry => entry.Amount)))
               .OrderByDescending(item => item.Total)
               .FirstOrDefault() is { Name: not null } top
            ? top
            : throw Invalid(fact, "nenhuma despesa no período");

    /// <summary>
    /// Primeira palavra (só letras) da descrição dos lançamentos da categoria que aparecem em todos
    /// os três últimos meses completos, ex.: "NETFLIX.COM" → "netflix".
    /// </summary>
    private IEnumerable<string> RecurringKeywords(EvalFact fact)
    {
        var currentMonth = new DateTime(EvalSeed.Today.Year, EvalSeed.Today.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var months = Enumerable.Range(1, 3).Select(offset => currentMonth.AddMonths(-offset).ToString("yyyy-MM", CultureInfo.InvariantCulture)).ToHashSet();
        var category = EvalText.Normalize(fact.Category);

        var keywords = _entries
            .Where(entry => !entry.IsIncome && entry.TotalInstallments <= 1 && EvalText.Normalize(entry.CategoryName) == category)
            .GroupBy(entry => entry.Description)
            .Where(group => months.All(month => group.Any(entry => entry.Date.ToString("yyyy-MM", CultureInfo.InvariantCulture) == month)))
            .Select(group => new string(EvalText.Normalize(group.Key).TakeWhile(char.IsLetter).ToArray()))
            .Where(keyword => keyword.Length > 0)
            .Distinct()
            .OrderBy(keyword => keyword, StringComparer.Ordinal)
            .ToList();

        return keywords.Count > 0 ? keywords : throw Invalid(fact, "nenhuma recorrência na categoria");
    }

    private Account FindAccount(EvalFact fact)
        => _seed.Accounts.SingleOrDefault(account => EvalText.Normalize(account.Name) == EvalText.Normalize(fact.Account))
           ?? throw Invalid(fact, "conta não encontrada");

    /// <summary>Fatura do mês de referência ou, sem mês, a aberta do cartão.</summary>
    private CreditCardInvoice FindInvoice(EvalFact fact)
    {
        var card = _seed.Cards.SingleOrDefault(item => EvalText.Normalize(item.Name).Contains(EvalText.Normalize(fact.Card), StringComparison.Ordinal))
                   ?? throw Invalid(fact, "cartão não encontrado");
        var invoices = _seed.Invoices.Where(invoice => invoice.CreditCardId == card.Id).ToList();

        var invoice = fact.ReferenceMonth is null
            ? invoices.Where(item => item.Status == InvoiceStatus.Open).MinBy(item => item.ReferenceMonth, StringComparer.Ordinal)
            : invoices.SingleOrDefault(item => item.ReferenceMonth == fact.ReferenceMonth);

        return invoice ?? throw Invalid(fact, "fatura não encontrada");
    }

    /// <summary>"10/12" ou "10 de dezembro".</summary>
    private static IReadOnlyList<string> DateTexts(DateTime date)
        => [date.ToString("dd/MM", CultureInfo.InvariantCulture), $"{date.Day} de {date.ToString("MMMM", PtBr)}"];

    private static List<LedgerEntry> BuildEntries(EvalSeedData seed)
    {
        var categories = seed.Categories.ToDictionary(category => category.Id, category => category.Name);
        string CategoryName(string? id) => id is not null && categories.TryGetValue(id, out var name) ? name : "Sem categoria";

        var invoicePayments = seed.Invoices
            .Where(invoice => invoice.PaymentTransactionId is not null)
            .Select(invoice => invoice.PaymentTransactionId!)
            .ToHashSet();

        var entries = seed.Transactions
            .Where(transaction => !transaction.IsDeleted
                                  && transaction.Status != TransactionStatus.Cancelled
                                  && !invoicePayments.Contains(transaction.Id)
                                  && transaction.Type is TransactionType.Income or TransactionType.Expense)
            .Select(transaction => new LedgerEntry(
                transaction.Date.Date,
                transaction.Amount,
                transaction.Type == TransactionType.Income,
                CategoryName(transaction.CategoryId),
                transaction.Description,
                "conta",
                1))
            .ToList();

        entries.AddRange(seed.CardItems
            .Where(item => !item.IsDeleted)
            .Select(item => new LedgerEntry(
                EvalSeed.InstallmentDate(item),
                item.InstallmentAmount,
                false,
                CategoryName(item.CategoryId),
                item.Description,
                "cartao",
                item.TotalInstallments)));

        return entries;
    }

    private static InvalidOperationException Invalid(EvalFact fact, string reason)
        => new($"Fato \"{fact.Kind}\" inválido ({reason}).");
}
