using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using MoneyManager.Observability;
using TransactionSchedulerWorker.WorkerHost.Options;
using TransactionSchedulerWorker.WorkerHost.Services;

namespace TransactionSchedulerWorker.WorkerHost.DependencyInjection;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddWorkerHost(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddMoneyManagerServicesForWorker(configuration);

        services
            .AddOptions<WorkerOptions>()
            .Bind(configuration.GetSection(WorkerOptions.SectionName))
            .ValidateOnStart();

        services
            .AddOptions<ScheduleOptions>()
            .Bind(configuration.GetSection(ScheduleOptions.SectionName))
            .ValidateOnStart();

        services
            .AddOptions<CreditCardInvoiceScheduleOptions>()
            .Bind(configuration.GetSection(CreditCardInvoiceScheduleOptions.SectionName))
            .ValidateOnStart();

        services
            .AddOptions<FinancialHealthSnapshotScheduleOptions>()
            .Bind(configuration.GetSection(FinancialHealthSnapshotScheduleOptions.SectionName))
            .ValidateOnStart();

        services
            .AddOptions<SubscriptionExpirationScheduleOptions>()
            .Bind(configuration.GetSection(SubscriptionExpirationScheduleOptions.SectionName))
            .ValidateOnStart();

        services
            .AddOptions<AssistantRetentionScheduleOptions>()
            .Bind(configuration.GetSection(AssistantRetentionScheduleOptions.SectionName))
            // Prazo fora da faixa apagaria conversas recentes: o Worker nem sobe
            .Validate(
                o => o.RetentionMonths is >= AssistantRetentionScheduleOptions.MinRetentionMonths
                    and <= AssistantRetentionScheduleOptions.MaxRetentionMonths,
                $"{AssistantRetentionScheduleOptions.SectionName}:RetentionMonths deve ficar entre " +
                $"{AssistantRetentionScheduleOptions.MinRetentionMonths} e {AssistantRetentionScheduleOptions.MaxRetentionMonths}.")
            .ValidateOnStart();

        services
            .AddOptions<InactivityNoticeScheduleOptions>()
            .Bind(configuration.GetSection(InactivityNoticeScheduleOptions.SectionName))
            // Marcos, limite ou horário fora da faixa mudariam quem recebe e-mail: o Worker nem sobe
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<InactivityNoticeScheduleOptions>, InactivityNoticeScheduleOptionsValidation>();

        services
            .AddOptions<BankSyncOptions>()
            .Bind(configuration.GetSection(BankSyncOptions.SectionName))
            .ValidateOnStart();

        services
            .AddOptions<InvoiceImportOptions>()
            .Bind(configuration.GetSection(InvoiceImportOptions.SectionName))
            .ValidateOnStart();

        services
            .AddOptions<StatementImportOptions>()
            .Bind(configuration.GetSection(StatementImportOptions.SectionName))
            .ValidateOnStart();

        services
            .AddOptions<EmailOutboxOptions>()
            .Bind(configuration.GetSection(EmailOutboxOptions.SectionName))
            .ValidateOnStart();

        services
            .AddOptions<InactiveAccountDeletionOptions>()
            .Bind(configuration.GetSection(InactiveAccountDeletionOptions.SectionName))
            .Validate(
                o => o.IsValid(),
                $"{InactiveAccountDeletionOptions.SectionName}:PollIntervalSeconds deve ficar entre " +
                $"{InactiveAccountDeletionOptions.MinPollIntervalSeconds} e {InactiveAccountDeletionOptions.MaxPollIntervalSeconds}.")
            .ValidateOnStart();

        services.AddSingleton<ITimeProvider>(sp => new SystemTimeProvider(TimeProvider.System));
        services.AddProcessLogger();

        // Only recurring transactions are processed by the worker.
        services.AddScoped<ITransactionScheduleProcessor, RecurringTransactionsProcessor>();
        services.AddScoped<CreditCardInvoiceProcessor>();
        services.AddScoped<FinancialHealthSnapshotProcessor>();

        services.AddScoped<SubscriptionExpirationProcessor>();
        services.AddScoped<BankSyncProcessor>();
        services.AddScoped<InvoiceImportProcessor>();
        services.AddScoped<StatementImportProcessor>();
        services.AddScoped<AssistantRetentionProcessor>();
        services.AddScoped<EmailOutboxProcessor>();
        services.AddScoped<InactivityNoticeProcessor>();
        services.AddScoped<InactiveAccountDeletionProcessor>();

        services.AddHostedService<ScheduledTransactionWorker>();
        services.AddHostedService<CreditCardInvoiceWorker>();
        services.AddHostedService<FinancialHealthSnapshotWorker>();
        services.AddHostedService<SubscriptionExpirationWorker>();
        services.AddHostedService<BankSyncWorker>();
        services.AddHostedService<InvoiceImportWorker>();
        services.AddHostedService<StatementImportWorker>();
        services.AddHostedService<AssistantRetentionWorker>();
        services.AddHostedService<EmailOutboxWorker>();
        services.AddHostedService<InactivityNoticeWorker>();
        services.AddHostedService<InactiveAccountDeletionWorker>();

        return services;
    }
}
