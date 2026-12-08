using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Interfaces;

namespace MoneyManager.Application.Services;

/// <summary>
/// Coleção do MongoDB que guarda dados de um usuário e é apagada no fluxo LGPD.
/// </summary>
public abstract class UserDataCollection
{
    protected UserDataCollection(string collectionName, Type entityType)
    {
        CollectionName = collectionName;
        EntityType = entityType;
    }

    /// <summary>Nome da coleção no MongoDB.</summary>
    public string CollectionName { get; }

    /// <summary>Tipo da entidade do domínio guardada na coleção.</summary>
    public Type EntityType { get; }

    /// <summary>Apaga fisicamente todos os documentos do usuário na coleção.</summary>
    public abstract Task DeleteByUserIdAsync(IUnitOfWork unitOfWork, string userId);

    /// <summary>Conta no banco os documentos do usuário na coleção, sem carregá-los.</summary>
    public abstract Task<long> CountByUserIdAsync(IUnitOfWork unitOfWork, string userId);

    /// <summary>Identificadores de usuário distintos presentes na coleção.</summary>
    public abstract Task<IReadOnlyList<string>> GetDistinctUserIdsAsync(IUnitOfWork unitOfWork);

    /// <summary>Apaga os documentos desses usuários e devolve a quantidade apagada.</summary>
    public abstract Task<long> DeleteByUserIdsAsync(IUnitOfWork unitOfWork, IEnumerable<string> userIds);
}

/// <summary>
/// Entidade com identificador de usuário que, de propósito, não é apagada no fluxo LGPD.
/// </summary>
public sealed record UserDataExemption(Type EntityType, string Justification);

/// <summary>
/// Quantidade de documentos de um usuário em uma coleção de <see cref="UserDataCollections.All"/>.
/// </summary>
public sealed record UserDataCollectionCount(string CollectionName, long Count);

/// <summary>
/// Fonte única das coleções com dados de usuário. É usada pela exclusão de conta e deve
/// receber toda coleção nova que guarde dados de usuário (o teste de cobertura falha se
/// uma entidade com <c>UserId</c> ficar fora desta lista e de <see cref="Exceptions"/>).
/// Também é a base da contagem mostrada antes da exclusão e da limpeza de dados órfãos.
/// </summary>
public static class UserDataCollections
{
    /// <summary>
    /// Coleções na ordem de exclusão: primeiro as origens que geram dados novos, depois
    /// lançamentos e faturas, depois cadastros, preferências e demais dados e, por fim, as
    /// conversas com o assistente.
    /// O usuário não entra na lista: ele é apagado por último, à parte.
    /// </summary>
    public static IReadOnlyList<UserDataCollection> All { get; } =
    [
        // Origens: geram dados novos (sync bancário, recorrências, importações de fatura e de extrato)
        Create<BankConnection>("bank_connections", u => u.BankConnections),
        Create<RecurringTransaction>("recurring_transactions", u => u.RecurringTransactions),
        Create<CreditCardInvoiceImportFile>("credit_card_invoice_import_files", u => u.CreditCardInvoiceImportFiles),
        Create<CreditCardInvoiceImport>("credit_card_invoice_imports", u => u.CreditCardInvoiceImports),
        Create<AccountStatementImportFile>("account_statement_import_files", u => u.AccountStatementImportFiles),
        Create<AccountStatementImport>("account_statement_imports", u => u.AccountStatementImports),

        // Lançamentos e faturas
        Create<Transaction>("transactions", u => u.Transactions),
        Create<CreditCardTransaction>("credit_card_transactions", u => u.CreditCardTransactions),
        Create<CreditCardInvoice>("credit_card_invoices", u => u.CreditCardInvoices),

        // Cadastros
        Create<Account>("accounts", u => u.Accounts),
        Create<CreditCard>("credit_cards", u => u.CreditCards),
        Create<Category>("categories", u => u.Categories),
        Create<Budget>("budgets", u => u.Budgets),

        // Preferências e demais dados
        Create<UserSettings>("user_settings", u => u.UserSettings),
        Create<FinancialHealthSettings>("financial_health_settings", u => u.FinancialHealthSettings),
        Create<PatrimonyBucket>("patrimony_buckets", u => u.PatrimonyBuckets),
        Create<MonthlySnapshot>("monthly_snapshots", u => u.MonthlySnapshots),
        Create<Subscription>("subscriptions", u => u.Subscriptions),
        Create<UserReport>("user_reports", u => u.UserReports),
        Create<UserPresence>("user_presences", u => u.UserPresences),
        Create<EmailOutboxItem>("email_outbox", u => u.EmailOutbox),
        Create<UserToken>("user_tokens", u => u.UserTokens),
        Create<UserInactivityNotice>("user_inactivity_notices", u => u.UserInactivityNotices),

        // Assistente financeiro: propostas e mensagens antes das conversas a que pertencem
        Create<AssistantPendingAction>("assistant_pending_actions", u => u.AssistantPendingActions),
        Create<AssistantMessage>("assistant_messages", u => u.AssistantMessages),
        Create<AssistantConversation>("assistant_conversations", u => u.AssistantConversations),
    ];

    /// <summary>
    /// Entidades com identificador de usuário mantidas de propósito, cada uma com a
    /// justificativa. Não são apagadas com a conta nem alcançadas pela limpeza de dados órfãos,
    /// que usa só <see cref="All"/>.
    /// </summary>
    public static IReadOnlyList<UserDataExemption> Exceptions { get; } =
    [
        new(
            typeof(InactiveAccountDeletionRequest),
            "Registro administrativo da exclusão de conta inativa pelo admin (especificação 015): guarda só o ID "
            + "do usuário, o admin, o motivo, a situação e as contagens apagadas, sem e-mail ou nome. É o "
            + "registro do resultado da própria exclusão, por isso sobrevive a ela."),
    ];

    /// <summary>
    /// Conta no banco, sem carregar documentos, os documentos do usuário em cada coleção da
    /// lista, na ordem de <see cref="All"/>. Uma consulta por coleção.
    /// </summary>
    public static async Task<IReadOnlyList<UserDataCollectionCount>> CountPerCollectionAsync(
        IUnitOfWork unitOfWork,
        string userId)
    {
        var counts = new List<UserDataCollectionCount>(All.Count);
        foreach (var collection in All)
        {
            counts.Add(new UserDataCollectionCount(
                collection.CollectionName,
                await collection.CountByUserIdAsync(unitOfWork, userId)));
        }

        return counts;
    }

    private static UserDataCollection Create<T>(string collectionName, Func<IUnitOfWork, IRepository<T>> repository)
        where T : class
        => new RepositoryUserDataCollection<T>(collectionName, repository);

    private sealed class RepositoryUserDataCollection<T> : UserDataCollection where T : class
    {
        private readonly Func<IUnitOfWork, IRepository<T>> _repository;

        public RepositoryUserDataCollection(string collectionName, Func<IUnitOfWork, IRepository<T>> repository)
            : base(collectionName, typeof(T))
        {
            _repository = repository;
        }

        public override Task DeleteByUserIdAsync(IUnitOfWork unitOfWork, string userId)
            => _repository(unitOfWork).DeleteManyByUserIdAsync(userId);

        public override Task<long> CountByUserIdAsync(IUnitOfWork unitOfWork, string userId)
            => _repository(unitOfWork).CountByUserIdAsync(userId);

        public override Task<IReadOnlyList<string>> GetDistinctUserIdsAsync(IUnitOfWork unitOfWork)
            => _repository(unitOfWork).GetDistinctUserIdsAsync();

        public override Task<long> DeleteByUserIdsAsync(IUnitOfWork unitOfWork, IEnumerable<string> userIds)
            => _repository(unitOfWork).DeleteManyByUserIdsAsync(userIds);
    }
}
