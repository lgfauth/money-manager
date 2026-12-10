using System.Net.Http;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading.RateLimiting;
using FluentValidation;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.IdentityModel.Tokens;
using MoneyManager.Application.Services;
using MoneyManager.Application.Services.Assistant;
using MoneyManager.Application.Services.Assistant.Tools;
using MoneyManager.Application.Services.Email;
using MoneyManager.Application.Validators;
using MoneyManager.Domain.Interfaces;
using MoneyManager.Infrastructure.Configuration;
using MoneyManager.Infrastructure.Data;
using MoneyManager.Infrastructure.Repositories;
using MoneyManager.Infrastructure.Security;
using MoneyManager.Infrastructure.Services;
using MoneyManager.Infrastructure.Services.AI;
using MoneyManager.Observability;
using MoneyManager.Presentation.Middlewares;
using MoneyManager.Presentation.RateLimiting;
using NLog.Web;

var builder = WebApplication.CreateBuilder(args);

// Configure NLog
builder.Host.UseNLog();

// Configure MongoDB
var mongoSettings = builder.Configuration.GetSection("MongoDB").Get<MongoSettings>() ?? new MongoSettings();

// Valida que a connection string não é o placeholder de exemplo
if (mongoSettings.ConnectionString.Contains("mongo_connection_string"))
    throw new InvalidOperationException("MongoDB ConnectionString não configurada. Defina a variável de ambiente MongoDB__ConnectionString.");

builder.Services.AddSingleton(mongoSettings);
builder.Services.AddSingleton<MongoContext>();

// Register repositories and unit of work
builder.Services.AddScoped<IUnitOfWork, UnitOfWork>();

// Register application services
builder.Services.AddMemoryCache();
builder.Services.AddSingleton<ITokenBlacklistService, TokenBlacklistService>();
builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddScoped<IUserPresenceService, UserPresenceService>();
builder.Services.AddScoped<ITokenService, TokenService>();
builder.Services.AddScoped<ICategoryService, CategoryService>();
builder.Services.AddScoped<IAccountService, AccountService>();
builder.Services.AddScoped<ITransactionService, TransactionService>();
builder.Services.AddScoped<IBudgetService, BudgetService>();
builder.Services.AddScoped<IReportService, ReportService>();
builder.Services.AddScoped<IDashboardService, DashboardService>();
builder.Services.AddScoped<IRecurringTransactionService, RecurringTransactionService>();
builder.Services.AddScoped<IUserSettingsService, UserSettingsService>();
builder.Services.AddScoped<IUserProfileService, UserProfileService>();

// Confirmação de e-mail (especificação 013): a API só grava na fila (email_outbox); quem envia é o
// Worker. Da seção "Email" a API usa só a URL do Web, para montar os links.
var emailOptions = builder.Configuration.GetSection(EmailOptions.SectionName).Get<EmailOptions>() ?? new EmailOptions();
if (!Uri.TryCreate(emailOptions.WebBaseUrl, UriKind.Absolute, out var webBaseUri)
    || (webBaseUri.Scheme != Uri.UriSchemeHttp && webBaseUri.Scheme != Uri.UriSchemeHttps))
    throw new InvalidOperationException("Email:WebBaseUrl deve ser uma URL http(s) absoluta (variável Email__WebBaseUrl).");
builder.Services.AddSingleton(emailOptions);
builder.Services.AddScoped<IEmailOutboxService, EmailOutboxService>();
builder.Services.AddScoped<IUserTokenService, UserTokenService>();
// Desativação dos lembretes de ausência pelo link do e-mail, sem login (especificação 014)
builder.Services.AddScoped<IInactivityReminderOptOutService, InactivityReminderOptOutService>();
// Bloqueio de quem passou do prazo sem confirmar o e-mail: desligado por padrão
// (EmailConfirmation__EnforceAfterDeadline); só ligar com o envio pelo domínio funcionando
builder.Services.AddSingleton(
    builder.Configuration.GetSection(EmailConfirmationEnforcementOptions.SectionName).Get<EmailConfirmationEnforcementOptions>()
    ?? new EmailConfirmationEnforcementOptions());
builder.Services.AddScoped<IEmailConfirmationEnforcementService, EmailConfirmationEnforcementService>();
builder.Services.AddScoped<IEmailConfirmationService, EmailConfirmationService>();
builder.Services.AddScoped<IPasswordResetService, PasswordResetService>();
builder.Services.AddScoped<IOnboardingService, OnboardingService>();
builder.Services.AddScoped<IAccountDeletionService, AccountDeletionService>();
builder.Services.AddScoped<IUserReportService, UserReportService>();
builder.Services.AddScoped<ICreditCardInvoiceService, CreditCardInvoiceService>();
builder.Services.AddScoped<ICreditCardService, CreditCardService>();
builder.Services.AddScoped<ICreditCardTransactionService, CreditCardTransactionService>();
builder.Services.AddScoped<IFinancialHealthService, FinancialHealthService>();
builder.Services.AddScoped<ICreditCardImportEligibilityService, CreditCardImportEligibilityService>();
builder.Services.AddScoped<IInvoiceImportReviewService, InvoiceImportReviewService>();
builder.Services.AddScoped<ICreditCardInvoiceImportService, CreditCardInvoiceImportService>();
builder.Services.AddScoped<IStatementImportReviewService, StatementImportReviewService>();
builder.Services.AddScoped<IAccountStatementImportEligibilityService, AccountStatementImportEligibilityService>();
builder.Services.AddScoped<IAccountStatementImportService, AccountStatementImportService>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.Configure<ImageNormalizationOptions>(builder.Configuration.GetSection(ImageNormalizationOptions.SectionName));
builder.Services.AddSingleton<IImageNormalizationService, SkiaImageNormalizationService>();
builder.Services.AddSingleton<ISpreadsheetTextExtractor, MoneyManager.Infrastructure.Services.Spreadsheets.XlsxTextExtractor>();
// Leitura de OFX (importação de extrato de conta e de fatura de cartão): sem IA, sem pacote externo
builder.Services.AddSingleton<IOfxStatementReader, MoneyManager.Infrastructure.Services.Statements.OfxStatementReader>();
builder.Services.AddSingleton<IOfxCreditCardStatementReader, MoneyManager.Infrastructure.Services.Statements.OfxCreditCardStatementReader>();

// Leitura de comprovante pela IA (Anthropic): cliente do SDK registrado em um só ponto
// (100 segundos, o tempo limite padrão do HttpClient)
builder.Services.AddAnthropicClient(TimeSpan.FromSeconds(100));
builder.Services.AddScoped<IReceiptAnalysisService, AnthropicReceiptAnalysisService>();

// Assistente financeiro (especificação 009): limites técnicos e tabela de preços da seção "Assistant"
var assistantOptions = builder.Configuration.GetSection(AssistantOptions.SectionName).Get<AssistantOptions>() ?? new AssistantOptions();
builder.Services.AddSingleton(assistantOptions);
builder.Services.AddSingleton<IAssistantCostCalculator, AssistantCostCalculator>();

// Ferramentas do assistente: cada uma é um IAssistantTool; o ToolRegistry monta o catálogo
builder.Services.AddScoped<IAssistantTool, SearchTransactionsTool>();
builder.Services.AddScoped<IAssistantTool, CategorySummaryTool>();
builder.Services.AddScoped<IAssistantTool, AccountBalancesTool>();
builder.Services.AddScoped<IAssistantTool, ComparePeriodsTool>();
builder.Services.AddScoped<IAssistantTool, CardInvoiceTool>();
builder.Services.AddScoped<IAssistantTool, ListCategoriesTool>();
builder.Services.AddScoped<IAssistantTool, DetectRecurrencesTool>();
// Ferramentas de escrita (uma transação e lote): só criam a proposta; quem grava é o
// IAssistantActionService, na confirmação
builder.Services.AddScoped<IAssistantTool, ProposeRecategorizationTool>();
builder.Services.AddScoped<IAssistantTool, ProposeRecategorizationsTool>();
builder.Services.AddScoped<IToolRegistry, ToolRegistry>();

// Loop do agente: cliente do SDK próprio, com novas tentativas só para o assistente; cada tentativa
// tem no máximo o tempo total da pergunta, que o loop também controla
builder.Services.AddAnthropicAssistantLlmClient(assistantOptions.MaxRetries, TimeSpan.FromSeconds(assistantOptions.TimeoutSeconds));
builder.Services.AddScoped<IAssistantAccessService, AssistantAccessService>();
builder.Services.AddScoped<IAssistantService, AssistantService>();
builder.Services.AddScoped<IAssistantConversationService, AssistantConversationService>();
builder.Services.AddScoped<IAssistantActionService, AssistantActionService>();

// Registro de serviços de assinatura — HttpClient com suporte a certificado mTLS (exigido pelo Banco Central)
builder.Services.AddHttpClient("efiBank")
    .ConfigurePrimaryHttpMessageHandler(sp =>
    {
        var config = sp.GetRequiredService<IConfiguration>();
        var certPath = config["Efi:CertificatePath"] ?? string.Empty;
        var certPassword = config["Efi:CertificatePassword"] ?? string.Empty;

        var handler = new HttpClientHandler();

        // Carrega o certificado .p12 apenas se o caminho estiver configurado e o arquivo existir
        var isPlaceholder = certPath.Contains("strong_text_for_secret_here");
        if (!string.IsNullOrEmpty(certPath) && !isPlaceholder && File.Exists(certPath))
        {
            try
            {
                var cert = string.IsNullOrEmpty(certPassword)
                    ? new X509Certificate2(certPath)
                    : new X509Certificate2(certPath, certPassword);
                handler.ClientCertificates.Add(cert);
            }
            catch (Exception ex)
            {
                var log = sp.GetRequiredService<ILoggerFactory>().CreateLogger("EfiBankHandler");
                log.LogWarning(ex, "Certificado mTLS Efí Bank não pôde ser carregado de {Path}", certPath);
            }
        }

        return handler;
    });
builder.Services.AddScoped<IPaymentGateway, EfiBankPaymentGateway>();
builder.Services.AddScoped<ISubscriptionService, SubscriptionService>();

// Registro de serviços de conexão bancária via Banco MCP
builder.Services.AddHttpClient("bancoMcp");
builder.Services.AddScoped<IBankMcpClient, BankMcpClient>();
builder.Services.AddScoped<IEncryptionService, AesEncryptionService>();
builder.Services.AddScoped<IBankConnectionService, BankConnectionService>();
builder.Services.AddScoped<IOpenBankingCategoryMigrationService, OpenBankingCategoryMigrationService>();

// Register structured process logger
builder.Services.AddProcessLogger();

// Register validators
builder.Services.AddValidatorsFromAssembly(typeof(RegisterRequestValidator).Assembly);

// Rate limiting: autenticação (proteção contra brute-force) e perguntas ao assistente
builder.Services.AddRateLimiter(options =>
{
    options.AddFixedWindowLimiter("auth", config =>
    {
        config.PermitLimit = 10;
        config.Window = TimeSpan.FromMinutes(1);
        config.QueueLimit = 0;
    });
    // Perguntas ao assistente: por usuário, Assistant:RateLimitPerMinute por minuto
    options.AddPolicy<string, AssistantRateLimiterPolicy>(AssistantRateLimiterPolicy.PolicyName);
    // Preferências de e-mail sem login (link e clique único dos lembretes): por IP, fora do "auth"
    options.AddPolicy<string, EmailPreferencesRateLimiterPolicy>(EmailPreferencesRateLimiterPolicy.PolicyName);
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
});

// Configure JWT authentication
var jwtSettings = builder.Configuration.GetSection("Jwt");
var secretKey = jwtSettings["SecretKey"]
    ?? throw new InvalidOperationException("JWT SecretKey não configurada. Defina a variável de ambiente Jwt__SecretKey.");

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secretKey)),
            ValidateIssuer = true,
            ValidIssuer = jwtSettings["Issuer"],
            ValidateAudience = true,
            ValidAudience = jwtSettings["Audience"],
            ValidateLifetime = true,
            ClockSkew = TimeSpan.Zero
        };

        // Lê o JWT do cookie httpOnly quando não há Authorization header
        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = ctx =>
            {
                if (string.IsNullOrEmpty(ctx.Token))
                    ctx.Token = ctx.Request.Cookies["mm_access_token"];
                return Task.CompletedTask;
            },
            OnTokenValidated = ctx =>
            {
                var blacklist = ctx.HttpContext.RequestServices.GetRequiredService<ITokenBlacklistService>();
                var jti = ctx.Principal?.FindFirst(System.IdentityModel.Tokens.Jwt.JwtRegisteredClaimNames.Jti)?.Value;
                if (jti != null && blacklist.IsRevoked(jti))
                    ctx.Fail("Token revogado");
                return Task.CompletedTask;
            }
        };
    });

// Add controllers
builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.Converters.Add(
            new System.Text.Json.Serialization.JsonStringEnumConverter());
        options.JsonSerializerOptions.Converters.Add(
            new MoneyManager.Api.Operational.Extensions.NullableDateTimeConverter());
    });

// Configure forwarded headers for Railway (proxy behind HTTPS)
builder.Services.Configure<Microsoft.AspNetCore.Builder.ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedFor |
                               Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedProto;
    options.KnownNetworks.Clear();
    options.KnownProxies.Clear();
});

// Add Swagger
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new Microsoft.OpenApi.Models.OpenApiInfo
    {
        Title = "MoneyManager API",
        Version = "v1",
        Description = "API para gerenciamento financeiro pessoal"
    });

    // Add JWT to Swagger
    c.AddSecurityDefinition("Bearer", new Microsoft.OpenApi.Models.OpenApiSecurityScheme
    {
        Description = "JWT Authorization header using the Bearer scheme. Enter 'Bearer' [space] and then your token.",
        Name = "Authorization",
        In = Microsoft.OpenApi.Models.ParameterLocation.Header,
        Type = Microsoft.OpenApi.Models.SecuritySchemeType.ApiKey,
        Scheme = "Bearer"
    });

    c.AddSecurityRequirement(new Microsoft.OpenApi.Models.OpenApiSecurityRequirement
    {
        {
            new Microsoft.OpenApi.Models.OpenApiSecurityScheme
            {
                Reference = new Microsoft.OpenApi.Models.OpenApiReference
                {
                    Type = Microsoft.OpenApi.Models.ReferenceType.SecurityScheme,
                    Id = "Bearer"
                }
            },
            new string[] { }
        }
    });
});

// Add CORS - Origens permitidas via configuração ou variável de ambiente ALLOWED_ORIGIN
var allowedOrigins = builder.Configuration.GetSection("AllowedOrigins").Get<string[]>() ?? Array.Empty<string>();

// Também aceita variável de ambiente ALLOWED_ORIGIN (string simples, suporta múltiplas separadas por vírgula)
var envOrigin = Environment.GetEnvironmentVariable("ALLOWED_ORIGIN");
if (!string.IsNullOrEmpty(envOrigin))
{
    var envOrigins = envOrigin.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    allowedOrigins = allowedOrigins.Concat(envOrigins).Distinct().ToArray();
}

Console.WriteLine($"[MoneyManager API] CORS AllowedOrigins: {string.Join(", ", allowedOrigins)}");

if (allowedOrigins.Length == 0)
{
    Console.WriteLine("[MoneyManager API] WARNING: No CORS origins configured. Set AllowedOrigins in appsettings or ALLOWED_ORIGIN env var.");
}

if (allowedOrigins.Length == 0)
    throw new InvalidOperationException(
        "CORS AllowedOrigins não configurado. Defina ALLOWED_ORIGIN ou AllowedOrigins no appsettings.");

builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
    {
        policy.WithOrigins(allowedOrigins)
              .WithMethods("GET", "POST", "PUT", "PATCH", "DELETE", "OPTIONS")
              .WithHeaders("Content-Type", "Authorization")
              .AllowCredentials();
    });
});

var app = builder.Build();

// Verificação das variáveis de ambiente: problema crítico interrompe a subida; o restante deixa o
// serviço "degraded" (log de erro na subida e status no /health)
var environmentReport = EnvironmentValidator.Validate(
    "MoneyManager.Api.Operational", app.Configuration, EnvironmentRequirements.OperationalApi);
EnvironmentValidator.ReportOrThrow(environmentReport, app.Services, failOnCritical: !app.Environment.IsDevelopment());

// Configure for Railway deployment (Railway injeta PORT; fallback 8080 mantém o comportamento atual)
app.Urls.Add($"http://0.0.0.0:{Environment.GetEnvironmentVariable("PORT") ?? "8080"}");

// Use forwarded headers FIRST (before any other middleware)
app.UseForwardedHeaders();

app.UseCors();

// Create MongoDB indexes (with error handling)
var startupLogger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Startup");
using (var scope = app.Services.CreateScope())
{
    try
    {
        var mongoContext = scope.ServiceProvider.GetRequiredService<MongoContext>();

        startupLogger.LogInformation("Testing MongoDB connection...");
        await mongoContext.TestConnectionAsync();
        startupLogger.LogInformation("MongoDB connection successful");

        startupLogger.LogInformation("Running MongoDB migrations...");
        await mongoContext.RunMigrationsAsync();
        startupLogger.LogInformation("MongoDB migrations completed");

        startupLogger.LogInformation("Creating MongoDB indexes...");
        await mongoContext.CreateIndexesAsync();
        startupLogger.LogInformation("MongoDB indexes created successfully");
    }
    catch (Exception ex)
    {
        startupLogger.LogError(ex, "MongoDB initialization failed. API started but MongoDB is not accessible");
    }
}

// Enable Swagger apenas em desenvolvimento
if (app.Environment.IsDevelopment())
{
    app.UseSwagger(c =>
    {
        c.PreSerializeFilters.Add((swagger, httpReq) =>
        {
            if (httpReq.Headers.ContainsKey("X-Forwarded-Proto"))
            {
                swagger.Servers = new List<Microsoft.OpenApi.Models.OpenApiServer>
                {
                    new Microsoft.OpenApi.Models.OpenApiServer { Url = $"https://{httpReq.Host.Value}" }
                };
            }
        });
    });

    app.UseSwaggerUI(c =>
    {
        c.SwaggerEndpoint("/swagger/v1/swagger.json", "MoneyManager API v1");
        c.RoutePrefix = string.Empty;
        c.DisplayRequestDuration();
        c.EnableDeepLinking();
    });
}

// RequestLoggingMiddleware envolve toda a pipeline — gera JSON estruturado por request
app.UseMiddleware<RequestLoggingMiddleware>();

// ExceptionHandlingMiddleware DEPOIS do CORS
app.UseMiddleware<ExceptionHandlingMiddleware>();

// Security headers em todas as respostas
app.Use(async (context, next) =>
{
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["X-Frame-Options"] = "DENY";
    context.Response.Headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
    context.Response.Headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
    if (!app.Environment.IsDevelopment())
        context.Response.Headers["Strict-Transport-Security"] = "max-age=63072000; includeSubDomains; preload";
    await next();
});

if (app.Environment.IsDevelopment())
{
    app.UseHttpsRedirection();
}
else
{
    app.UseHsts();
}

// Rate limiter depois da autenticação: a política do assistente particiona pelo usuário do JWT
app.UseAuthentication();
// Depois da autenticação (precisa do usuário) e antes do rate limit (requisição bloqueada não consome cota)
app.UseMiddleware<EmailConfirmationEnforcementMiddleware>();
app.UseRateLimiter();
app.UseAuthorization();

app.MapControllers();

// Sempre 200 para não derrubar o deploy no Railway; "status" indica "degraded" quando falta variável
app.MapGet("/health", () => Results.Ok(new
{
    status = environmentReport.Status,
    timestamp = DateTime.UtcNow,
    environment = app.Environment.EnvironmentName,
    environmentVariables = environmentReport.ToHealthPayload()
}));

app.MapGet("/", () => Results.Ok(new { status = "healthy" }));

app.Run();
