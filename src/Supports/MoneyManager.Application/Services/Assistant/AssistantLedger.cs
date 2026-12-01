using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Interfaces;

namespace MoneyManager.Application.Services.Assistant;

/// <summary>Lançamento do período com o identificador da transação de conta ou da compra de cartão.</summary>
internal sealed record AssistantLedgerEntry(string Id, ReportEntry Entry);

/// <summary>
/// Receitas e despesas de um usuário num período, com as mesmas regras da página de Relatórios
/// em regime de competência (<see cref="ReportEntryBuilder"/>): compra de cartão conta no mês de
/// cada parcela; transferências entre contas próprias, pagamentos de fatura e transações
/// canceladas ficam de fora.
/// </summary>
internal sealed class AssistantLedger
{
    private const string DefaultCurrency = "BRL";

    // Mesma janela retroativa do ReportService para achar parcelas que ainda caem no período
    private const int MaxInstallmentLookbackMonths = 48;

    private const int QueryMarginDays = 1;

    public const string UncategorizedId = "uncategorized";
    public const string UncategorizedName = "Sem categoria";

    private AssistantLedger(
        string currency,
        IReadOnlyDictionary<string, Account> accounts,
        IReadOnlyDictionary<string, CreditCard> cards,
        IReadOnlyDictionary<string, Category> categories,
        IReadOnlyList<AssistantLedgerEntry> entries)
    {
        Currency = currency;
        Accounts = accounts;
        Cards = cards;
        Categories = categories;
        Entries = entries;
    }

    /// <summary>Moeda principal do usuário; os totais consideram só ela.</summary>
    public string Currency { get; }

    public IReadOnlyDictionary<string, Account> Accounts { get; }

    public IReadOnlyDictionary<string, CreditCard> Cards { get; }

    /// <summary>Todas as categorias do usuário, inclusive excluídas, para resolver nomes antigos.</summary>
    public IReadOnlyDictionary<string, Category> Categories { get; }

    /// <summary>Lançamentos do período em todas as moedas.</summary>
    public IReadOnlyList<AssistantLedgerEntry> Entries { get; }

    public IEnumerable<AssistantLedgerEntry> PrimaryCurrencyEntries
        => Entries.Where(item => item.Entry.Currency == Currency);

    public int OtherCurrencyEntriesCount
        => Entries.Count(item => item.Entry.Currency != Currency);

    public static async Task<AssistantLedger> LoadAsync(IUnitOfWork unitOfWork, string userId, DateTime start, DateTime end)
    {
        var settingsTask = unitOfWork.UserSettings.GetByUserIdAsync(userId);
        var accountsTask = unitOfWork.Accounts.GetByUserIdAsync(userId);
        var cardsTask = unitOfWork.CreditCards.GetByUserAsync(userId);
        var categoriesTask = unitOfWork.Categories.GetByUserIdAsync(userId);
        var invoicesTask = unitOfWork.CreditCardInvoices.GetByUserAsync(userId);
        // Um dia de margem na consulta: datas sem fuso viram UTC pelo fuso da máquina no driver do
        // Mongo e cortariam lançamentos gravados à meia-noite UTC do primeiro dia. O recorte exato
        // do período é feito em memória, abaixo.
        var queryStart = start.Date.AddDays(-QueryMarginDays);
        var transactionsTask = unitOfWork.Transactions.GetByUserFromDateAsync(userId, queryStart);
        var cardItemsTask = unitOfWork.CreditCardTransactions.GetByUserFromPurchaseDateAsync(
            userId, queryStart, queryStart.AddMonths(-MaxInstallmentLookbackMonths));

        await Task.WhenAll(settingsTask, accountsTask, cardsTask, categoriesTask, invoicesTask, transactionsTask, cardItemsTask);

        var settings = (await settingsTask).FirstOrDefault();
        var currency = string.IsNullOrWhiteSpace(settings?.Currency) ? DefaultCurrency : settings.Currency;
        var accounts = (await accountsTask)
            .Where(account => account.UserId == userId && !account.IsDeleted)
            .ToDictionary(account => account.Id);
        var cards = (await cardsTask)
            .Where(card => card.UserId == userId && !card.IsDeleted)
            .ToDictionary(card => card.Id);
        var categories = (await categoriesTask)
            .Where(category => category.UserId == userId)
            .ToDictionary(category => category.Id);
        // Faturas só servem para reconhecer pagamentos de fatura e excluí-los; nada delas é exposto
        var invoices = (await invoicesTask).ToList();

        var entries = new List<AssistantLedgerEntry>();
        entries.AddRange(BuildAccountEntries(await transactionsTask, invoices, accounts, cards.Count > 0, userId));
        entries.AddRange(BuildCardEntries(await cardItemsTask, cards, userId));

        var periodEntries = entries
            .Where(item => item.Entry.Date >= start.Date && item.Entry.Date <= end.Date)
            .ToList();

        return new AssistantLedger(currency, accounts, cards, categories, periodEntries);
    }

    /// <summary>
    /// Encontra a categoria pedida pelo modelo, por id ou nome (sem diferenciar acentos e
    /// maiúsculas). Só considera categorias do próprio usuário: o id de uma categoria de outro
    /// usuário simplesmente não é encontrado. Devolve a mensagem de erro quando não achar uma única.
    /// </summary>
    public bool TryResolveCategoryFilter(string input, out IReadOnlySet<string> categoryKeys, out string error)
    {
        categoryKeys = new HashSet<string>();
        error = string.Empty;
        var value = input.Trim();
        var normalized = InvoiceImportText.Normalize(value);

        if (normalized == InvoiceImportText.Normalize(UncategorizedName))
        {
            categoryKeys = new HashSet<string> { UncategorizedId };
            return true;
        }

        if (Categories.TryGetValue(value, out var byId))
        {
            categoryKeys = new HashSet<string> { byId.Id };
            return true;
        }

        var active = Categories.Values.Where(category => !category.IsDeleted).ToList();
        var matches = active.Where(category => InvoiceImportText.Normalize(category.Name) == normalized).ToList();
        if (matches.Count == 0)
            matches = active.Where(category => InvoiceImportText.Normalize(category.Name).Contains(normalized, StringComparison.Ordinal)).ToList();

        // Nomes iguais (ex.: "Outros" em receita e em despesa) contam como a mesma categoria pedida
        var distinctNames = matches.Select(category => InvoiceImportText.Normalize(category.Name)).Distinct().Count();
        if (distinctNames == 1)
        {
            categoryKeys = matches.Select(category => category.Id).ToHashSet();
            return true;
        }

        var available = string.Join(", ", active.Select(category => category.Name).Distinct().OrderBy(name => name, StringComparer.CurrentCulture));
        error = matches.Count == 0
            ? $"Categoria \"{AssistantToolFormat.Truncate(value, 40)}\" não encontrada. Categorias do usuário: {available}."
            : $"Categoria \"{AssistantToolFormat.Truncate(value, 40)}\" é ambígua. Use um destes nomes: {string.Join(", ", matches.Select(category => category.Name).Distinct())}.";
        return false;
    }

    public string ResolveCategoryKey(string? categoryId)
        => !string.IsNullOrEmpty(categoryId) && Categories.ContainsKey(categoryId) ? categoryId : UncategorizedId;

    public string ResolveCategoryName(string? categoryId)
        => Categories.TryGetValue(ResolveCategoryKey(categoryId), out var category) ? category.Name : UncategorizedName;

    public string ResolveSourceName(ReportEntry entry)
        => entry.Source == ReportEntrySource.Account
            ? Accounts.TryGetValue(entry.SourceId, out var account) ? account.Name : "Conta"
            : Cards.TryGetValue(entry.SourceId, out var card) ? $"Cartão {card.Name}" : "Cartão";

    private static IEnumerable<AssistantLedgerEntry> BuildAccountEntries(
        IEnumerable<Transaction> transactions,
        IReadOnlyCollection<CreditCardInvoice> invoices,
        IReadOnlyDictionary<string, Account> accounts,
        bool hasCreditCards,
        string userId)
    {
        var invoicePaymentTransactionIds = invoices
            .Where(invoice => !string.IsNullOrEmpty(invoice.PaymentTransactionId))
            .Select(invoice => invoice.PaymentTransactionId!)
            .ToHashSet();

        foreach (var transaction in transactions)
        {
            if (transaction.UserId != userId || transaction.IsDeleted || !accounts.ContainsKey(transaction.AccountId))
                continue;

            var kind = ReportEntryBuilder.ClassifyAccountTransaction(transaction, invoicePaymentTransactionIds, hasCreditCards);
            if (kind is not (AccountTransactionKind.Income or AccountTransactionKind.Expense))
                continue;

            yield return new AssistantLedgerEntry(transaction.Id, ReportEntryBuilder.CreateAccountEntry(transaction, kind));
        }
    }

    private static IEnumerable<AssistantLedgerEntry> BuildCardEntries(
        IEnumerable<CreditCardTransaction> items,
        IReadOnlyDictionary<string, CreditCard> cards,
        string userId)
    {
        foreach (var item in items)
        {
            if (item.UserId != userId || item.IsDeleted)
                continue;

            // Mesmo cálculo do relatório (data da parcela e valor da parcela), item a item para manter o id
            var entry = ReportEntryBuilder.BuildAccrualCardEntries([item], cards).FirstOrDefault();
            if (entry is not null)
                yield return new AssistantLedgerEntry(item.Id, entry);
        }
    }
}

/// <summary>Período já validado de uma ferramenta, cortado em hoje como na página de Relatórios.</summary>
internal readonly record struct AssistantPeriod(DateTime Start, DateTime End)
{
    /// <summary>
    /// Períodos que avançam além de hoje terminam hoje (Brasília), como na página de Relatórios:
    /// "quanto gastei este mês" não inclui parcelas futuras do mês.
    /// </summary>
    public static AssistantPeriod Resolve(DateTime start, DateTime end, DateTime today)
    {
        if (start.Date <= today && end.Date > today)
            end = today;

        return new AssistantPeriod(start.Date, end.Date);
    }

    public string Label => AssistantToolFormat.PeriodLabel(Start, End);
}
