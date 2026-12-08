using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using MoneyManager.Application.Services;
using MoneyManager.Application.Services.Assistant;
using MoneyManager.Application.Services.Email;
using MoneyManager.Domain.Interfaces;
using MoneyManager.Infrastructure.Data;
using MoneyManager.Infrastructure.Observability;
using MoneyManager.Infrastructure.Repositories;
using MoneyManager.Infrastructure.Services;
using MoneyManager.Infrastructure.Services.AI;
using MoneyManager.Infrastructure.Services.Email;
using MoneyManager.Infrastructure.WorkerControl;
using MoneyManager.Observability;

namespace TransactionSchedulerWorker.WorkerHost.DependencyInjection;

internal static class ApplicationServicesExtensions
{
    internal static IServiceCollection AddMoneyManagerServicesForWorker(this IServiceCollection services, IConfiguration configuration)
    {
        // MongoDB
        var mongoSettings = configuration.GetSection("MongoDB").Get<MongoSettings>() ?? new MongoSettings();
        services.AddSingleton(mongoSettings);
        services.AddSingleton<MongoContext>();
        services.AddSingleton<MongoProcessLogStore>();
        services.AddSingleton<WorkerCommandQueueService>();
        services.AddSingleton<IProcessLogStore>(sp => sp.GetRequiredService<MongoProcessLogStore>());
        services.AddSingleton<IProcessLogHistoryReader>(sp => sp.GetRequiredService<MongoProcessLogStore>());

        // UoW + Services used by the processor
        services.AddScoped<IUnitOfWork, UnitOfWork>();
        services.AddScoped<IAccountService, AccountService>();
        services.AddScoped<ITransactionService, TransactionService>();
        services.AddScoped<IRecurringTransactionService, RecurringTransactionService>();
        services.AddScoped<ICreditCardInvoiceService, CreditCardInvoiceService>();
        services.AddScoped<ICreditCardService, CreditCardService>();
        services.AddScoped<ICreditCardTransactionService, CreditCardTransactionService>();

        // Conexão bancária
        services.AddHttpClient("bancoMcp");
        services.AddScoped<IBankMcpClient, BankMcpClient>();
        services.AddScoped<IEncryptionService, AesEncryptionService>();
        services.AddScoped<IBankConnectionService, BankConnectionService>();
        services.AddScoped<IOpenBankingCategoryMigrationService, OpenBankingCategoryMigrationService>();
        services.AddScoped<ISubscriptionService, SubscriptionService>();
        services.AddScoped<IPaymentGateway, NullPaymentGateway>();

        // Importação de fatura: leitura do documento pela IA (Anthropic). A chave e o modelo vêm de
        // Anthropic:ApiKey / Anthropic:Model, compartilhados com a API, pelo mesmo ponto de registro.
        services.AddAnthropicClient(TimeSpan.FromMinutes(10));
        services.AddScoped<IInvoiceDocumentAnalysisService, AnthropicInvoiceDocumentAnalysisService>();
        // Importação de extrato (PDF, imagens e .xlsx): leitura do documento pela IA (mesmo cliente),
        // regras e comparação com a conta, e o processamento da fila (StatementImportWorker)
        services.AddScoped<IStatementDocumentAnalysisService, AnthropicStatementDocumentAnalysisService>();
        services.AddScoped<IAccountStatementImportEligibilityService, AccountStatementImportEligibilityService>();
        services.AddScoped<IStatementImportReviewService, StatementImportReviewService>();
        services.AddScoped<IStatementImportProcessingService, StatementImportProcessingService>();
        services.AddScoped<ICreditCardImportEligibilityService, CreditCardImportEligibilityService>();
        services.AddScoped<IInvoiceImportReviewService, InvoiceImportReviewService>();
        services.AddScoped<IInvoiceImportProcessingService, InvoiceImportProcessingService>();

        // Retenção das conversas do assistente (AssistantRetentionWorker)
        services.AddScoped<IAssistantRetentionService, AssistantRetentionService>();

        // Fila de e-mails (EmailOutboxWorker): provedor de Email:Provider (Log ou Resend; só o Worker
        // fala com o Resend) e o processamento da fila
        services.AddEmailSender(configuration);
        services.AddScoped<IEmailOutboxProcessingService, EmailOutboxProcessingService>();

        // Avisos de ausência para usuários inativos (InactivityNoticeWorker, especificação 014): seleção,
        // reserva no controle, token de desativação do lembrete e gravação na fila de e-mails. Os links
        // usam Email:WebBaseUrl e Email:ApiBaseUrl, já validados pelo AddEmailSender.
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton(sp => sp.GetRequiredService<IOptions<EmailOptions>>().Value);
        services.AddScoped<IEmailOutboxService, EmailOutboxService>();
        services.AddScoped<IUserTokenService, UserTokenService>();
        services.AddScoped<IInactivityNoticeService, InactivityNoticeService>();

        // Exclusão de contas inativas pelo admin (InactiveAccountDeletionWorker, especificação 015): o
        // Worker executa os pedidos gravados pelo Backoffice, porque só ele (e a API Operacional) tem o
        // cliente do Banco MCP e a chave de criptografia para revogar o consentimento bancário
        services.AddScoped<IAccountDeletionService, AccountDeletionService>();
        services.AddScoped<IInactiveAccountDeletionProcessingService, InactiveAccountDeletionProcessingService>();

        return services;
    }
}

// Stub de IPaymentGateway para o contexto do worker — os jobs nunca invocam métodos de
// pagamento. Satisfaz o DI do SubscriptionService sem exigir credenciais Efí Bank no
// worker (mesmo padrão adotado no Backoffice).
file sealed class NullPaymentGateway : IPaymentGateway
{
    public string ProviderName => "none";
    public Task<CreateSubscriptionGatewayResult> CreateSubscriptionAsync(CreateSubscriptionGatewayRequest request) => throw new NotSupportedException();
    public Task CancelSubscriptionAsync(string externalSubscriptionId) => throw new NotSupportedException();
    public Task<WebhookValidationResult> ValidateAndParseWebhookAsync(string rawPayload, IDictionary<string, string> headers) => throw new NotSupportedException();
}
