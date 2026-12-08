using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Interfaces;
using MoneyManager.Infrastructure.Data;
using MoneyManager.Infrastructure.Repositories;

namespace MoneyManager.Infrastructure.Repositories;

public class UnitOfWork : IUnitOfWork
{
    private readonly MongoContext _context;
    private IUserRepository? _userRepository;
    private IRepository<Category>? _categoryRepository;
    private IRepository<Account>? _accountRepository;
    private ITransactionRepository? _transactionRepository;
    private IRepository<Budget>? _budgetRepository;
    private IRepository<RecurringTransaction>? _recurringTransactionRepository;
    private IUserSettingsRepository? _userSettingsRepository;
    private IRepository<UserReport>? _userReportRepository;
    private ICreditCardRepository? _creditCardRepository;
    private ICreditCardInvoiceRepository? _creditCardInvoiceRepository;
    private ICreditCardTransactionRepository? _creditCardTransactionRepository;
    private IFinancialHealthSettingsRepository? _financialHealthSettings;
    private IPatrimonyBucketRepository? _patrimonyBuckets;
    private IMonthlySnapshotRepository? _monthlySnapshots;
    private ISubscriptionRepository? _subscriptionRepository;
    private IBankConnectionRepository? _bankConnectionRepository;
    private ICreditCardInvoiceImportRepository? _creditCardInvoiceImportRepository;
    private ICreditCardInvoiceImportFileRepository? _creditCardInvoiceImportFileRepository;
    private IAccountStatementImportRepository? _accountStatementImportRepository;
    private IAccountStatementImportFileRepository? _accountStatementImportFileRepository;
    private IAssistantConversationRepository? _assistantConversationRepository;
    private IAssistantMessageRepository? _assistantMessageRepository;
    private IAssistantPromptRepository? _assistantPromptRepository;
    private IAssistantSettingsRepository? _assistantSettingsRepository;
    private IAssistantPendingActionRepository? _assistantPendingActionRepository;
    private IUserPresenceRepository? _userPresenceRepository;
    private IEmailOutboxRepository? _emailOutboxRepository;
    private IEmailTemplateRepository? _emailTemplateRepository;
    private IUserTokenRepository? _userTokenRepository;
    private IUserInactivityNoticeRepository? _userInactivityNoticeRepository;
    private IInactiveAccountDeletionRequestRepository? _inactiveAccountDeletionRequestRepository;

    public UnitOfWork(MongoContext context)
    {
        _context = context;
    }

    public IUserRepository Users => _userRepository ??= new UserRepository(_context);
    public IRepository<Category> Categories => _categoryRepository ??= new Repository<Category>(_context, "categories");
    public IRepository<Account> Accounts => _accountRepository ??= new Repository<Account>(_context, "accounts");
    public ITransactionRepository Transactions => _transactionRepository ??= new TransactionRepository(_context);
    public IRepository<Budget> Budgets => _budgetRepository ??= new Repository<Budget>(_context, "budgets");
    public IRepository<RecurringTransaction> RecurringTransactions => _recurringTransactionRepository ??= new Repository<RecurringTransaction>(_context, "recurring_transactions");
    public IUserSettingsRepository UserSettings => _userSettingsRepository ??= new UserSettingsRepository(_context);
    public IRepository<UserReport> UserReports => _userReportRepository ??= new Repository<UserReport>(_context, "user_reports");
    public ICreditCardRepository CreditCards => _creditCardRepository ??= new CreditCardRepository(_context);
    public ICreditCardInvoiceRepository CreditCardInvoices => _creditCardInvoiceRepository ??= new CreditCardInvoiceRepository(_context);
    public ICreditCardTransactionRepository CreditCardTransactions => _creditCardTransactionRepository ??= new CreditCardTransactionRepository(_context);
    public IFinancialHealthSettingsRepository FinancialHealthSettings => _financialHealthSettings ??= new FinancialHealthSettingsRepository(_context);
    public IPatrimonyBucketRepository PatrimonyBuckets => _patrimonyBuckets ??= new PatrimonyBucketRepository(_context);
    public IMonthlySnapshotRepository MonthlySnapshots => _monthlySnapshots ??= new MonthlySnapshotRepository(_context);
    public ISubscriptionRepository Subscriptions => _subscriptionRepository ??= new SubscriptionRepository(_context);
    public IBankConnectionRepository BankConnections => _bankConnectionRepository ??= new BankConnectionRepository(_context);
    public ICreditCardInvoiceImportRepository CreditCardInvoiceImports => _creditCardInvoiceImportRepository ??= new CreditCardInvoiceImportRepository(_context);
    public ICreditCardInvoiceImportFileRepository CreditCardInvoiceImportFiles => _creditCardInvoiceImportFileRepository ??= new CreditCardInvoiceImportFileRepository(_context);
    public IAccountStatementImportRepository AccountStatementImports => _accountStatementImportRepository ??= new AccountStatementImportRepository(_context);
    public IAccountStatementImportFileRepository AccountStatementImportFiles => _accountStatementImportFileRepository ??= new AccountStatementImportFileRepository(_context);
    public IAssistantConversationRepository AssistantConversations => _assistantConversationRepository ??= new AssistantConversationRepository(_context);
    public IAssistantMessageRepository AssistantMessages => _assistantMessageRepository ??= new AssistantMessageRepository(_context);
    public IAssistantPromptRepository AssistantPrompts => _assistantPromptRepository ??= new AssistantPromptRepository(_context);
    public IAssistantSettingsRepository AssistantSettings => _assistantSettingsRepository ??= new AssistantSettingsRepository(_context);
    public IAssistantPendingActionRepository AssistantPendingActions => _assistantPendingActionRepository ??= new AssistantPendingActionRepository(_context);
    public IUserPresenceRepository UserPresences => _userPresenceRepository ??= new UserPresenceRepository(_context);
    public IEmailOutboxRepository EmailOutbox => _emailOutboxRepository ??= new EmailOutboxRepository(_context);
    public IEmailTemplateRepository EmailTemplates => _emailTemplateRepository ??= new EmailTemplateRepository(_context);
    public IUserTokenRepository UserTokens => _userTokenRepository ??= new UserTokenRepository(_context);
    public IUserInactivityNoticeRepository UserInactivityNotices => _userInactivityNoticeRepository ??= new UserInactivityNoticeRepository(_context);
    public IInactiveAccountDeletionRequestRepository InactiveAccountDeletionRequests => _inactiveAccountDeletionRequestRepository ??= new InactiveAccountDeletionRequestRepository(_context);

    public async Task<int> SaveChangesAsync()
    {
        // MongoDB handles changes automatically, so this is a no-op
        // In a real scenario, you might handle transactions here
        return await Task.FromResult(0);
    }

    public void Dispose()
    {
        // Cleanup if needed
    }
}
