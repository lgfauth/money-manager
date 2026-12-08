namespace MoneyManager.Domain.Interfaces;

using MoneyManager.Domain.Entities;

public interface IUnitOfWork : IDisposable
{
    IUserRepository Users { get; }
    IRepository<Category> Categories { get; }
    IRepository<Account> Accounts { get; }
    ITransactionRepository Transactions { get; }
    IRepository<Budget> Budgets { get; }
    IRepository<RecurringTransaction> RecurringTransactions { get; }
    IUserSettingsRepository UserSettings { get; }
    IRepository<UserReport> UserReports { get; }
    ICreditCardRepository CreditCards { get; }
    ICreditCardInvoiceRepository CreditCardInvoices { get; }
    ICreditCardTransactionRepository CreditCardTransactions { get; }
    IFinancialHealthSettingsRepository FinancialHealthSettings { get; }
    IPatrimonyBucketRepository PatrimonyBuckets { get; }
    IMonthlySnapshotRepository MonthlySnapshots { get; }
    ISubscriptionRepository Subscriptions { get; }
    IBankConnectionRepository BankConnections { get; }
    ICreditCardInvoiceImportRepository CreditCardInvoiceImports { get; }
    ICreditCardInvoiceImportFileRepository CreditCardInvoiceImportFiles { get; }
    IAccountStatementImportRepository AccountStatementImports { get; }
    IAccountStatementImportFileRepository AccountStatementImportFiles { get; }
    IAssistantConversationRepository AssistantConversations { get; }
    IAssistantMessageRepository AssistantMessages { get; }
    IAssistantPromptRepository AssistantPrompts { get; }
    IAssistantSettingsRepository AssistantSettings { get; }
    IAssistantPendingActionRepository AssistantPendingActions { get; }
    IUserPresenceRepository UserPresences { get; }
    IEmailOutboxRepository EmailOutbox { get; }
    IEmailTemplateRepository EmailTemplates { get; }
    IUserTokenRepository UserTokens { get; }
    IUserInactivityNoticeRepository UserInactivityNotices { get; }
    IInactiveAccountDeletionRequestRepository InactiveAccountDeletionRequests { get; }
    Task<int> SaveChangesAsync();
}
