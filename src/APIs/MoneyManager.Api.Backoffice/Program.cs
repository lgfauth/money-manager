using System.Text;
using FluentValidation;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using MoneyManager.Api.Administration.Models;
using MoneyManager.Api.Administration.Services;
using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.Services;
using MoneyManager.Application.Services.Assistant;
using MoneyManager.Application.Validators;
using MoneyManager.Domain.Interfaces;
using MoneyManager.Infrastructure.Configuration;
using MoneyManager.Infrastructure.Data;
using MoneyManager.Infrastructure.Observability;
using MoneyManager.Infrastructure.Repositories;
using MoneyManager.Infrastructure.WorkerControl;
using MoneyManager.Observability;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton(new MongoSettings
{
    ConnectionString = builder.Configuration["MongoDB:ConnectionString"]
        ?? Environment.GetEnvironmentVariable("MongoDB__ConnectionString")
        ?? string.Empty,
    DatabaseName = builder.Configuration["MongoDB:DatabaseName"]
        ?? Environment.GetEnvironmentVariable("MongoDB__DatabaseName")
        ?? string.Empty
});
builder.Services.AddSingleton<MongoContext>();
builder.Services.AddSingleton<MongoProcessLogStore>();
builder.Services.AddSingleton<WorkerCommandQueueService>();
builder.Services.AddSingleton<IProcessLogStore>(sp => sp.GetRequiredService<MongoProcessLogStore>());
builder.Services.AddSingleton<IProcessLogHistoryReader>(sp => sp.GetRequiredService<MongoProcessLogStore>());

builder.Services.AddControllers();
builder.Services.AddSingleton<AdminTokenService>();
builder.Services.AddSingleton<AdminAuditService>();
builder.Services.AddSingleton<IAdminAuditRecorder>(sp => sp.GetRequiredService<AdminAuditService>());
builder.Services.AddSingleton<MoneyManager.Api.Administration.Services.LegalDocumentService>();
builder.Services.AddSingleton<MoneyManager.Api.Administration.Services.DocumentSeeder>();
builder.Services.AddScoped<IUnitOfWork, UnitOfWork>();
builder.Services.AddProcessLogger();

// Registro de serviços de assinatura — IPaymentGateway satisfeito com stub (Backoffice só usa fluxos admin, sem gateway).
builder.Services.AddMemoryCache();
builder.Services.AddHttpClient();
builder.Services.AddScoped<IPaymentGateway, NullPaymentGateway>();
builder.Services.AddScoped<ISubscriptionService, SubscriptionService>();
builder.Services.AddScoped<IOpenBankingCategoryMigrationService, OpenBankingCategoryMigrationService>();
builder.Services.AddScoped<IOrphanUserDataCleanupService, OrphanUserDataCleanupService>();
builder.Services.AddScoped<IValidator<ActivatePremiumRequestDto>, ActivatePremiumValidator>();

// Assistente financeiro (especificação 009): configurações e versões do prompt. A tabela de preços
// (Assistant:Pricing) limita os modelos que podem ser escolhidos e deve ser igual à da API Operacional.
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(
    builder.Configuration.GetSection(AssistantOptions.SectionName).Get<AssistantOptions>() ?? new AssistantOptions());
builder.Services.AddScoped<IAssistantAdminService, AssistantAdminService>();
builder.Services.AddScoped<IValidator<AssistantSettingsUpdateRequestDto>, AssistantSettingsUpdateValidator>();
builder.Services.AddScoped<IValidator<AssistantPromptCreateRequestDto>, AssistantPromptCreateValidator>();
// Dashboard do assistente: KPIs, séries, alertas e métricas por ferramenta
builder.Services.AddScoped<IAssistantMetricsService, AssistantMetricsService>();
builder.Services.AddScoped<IValidator<AssistantMetricsRequestDto>, AssistantMetricsRequestValidator>();
// Explorador de conversas: lista sem conteúdo e detalhe auditado
builder.Services.AddScoped<IAssistantMessageExplorerService, AssistantMessageExplorerService>();
builder.Services.AddScoped<IValidator<AssistantAdminMessageListRequestDto>, AssistantAdminMessageListValidator>();
// Uso dos usuários (especificação 012): presença, faixas de inatividade e resumo
builder.Services.AddScoped<IUserActivityAdminService, UserActivityAdminService>();
builder.Services.AddScoped<IValidator<UserActivityListRequestDto>, UserActivityListRequestValidator>();
builder.Services.AddScoped<IInactiveAccountDeletionAdminService, InactiveAccountDeletionAdminService>();
builder.Services.AddScoped<IValidator<InactiveAccountDeletionRequestDto>, InactiveAccountDeletionRequestValidator>();
// Templates de e-mail (especificação 013): edição, pré-visualização e envio de teste pela fila
builder.Services.AddScoped<IEmailOutboxService, EmailOutboxService>();
builder.Services.AddScoped<IEmailTemplateAdminService, EmailTemplateAdminService>();
builder.Services.AddScoped<IValidator<EmailTemplateUpdateRequestDto>, EmailTemplateUpdateValidator>();
builder.Services.AddScoped<IValidator<EmailTemplateSendTestRequestDto>, EmailTemplateSendTestValidator>();
builder.Services.AddSingleton<MoneyManager.Api.Administration.Services.EmailTemplateSeeder>();

var adminIssuer = builder.Configuration["AdminAuth:Issuer"] ?? "MoneyManager.Admin";
var adminAudience = builder.Configuration["AdminAuth:Audience"] ?? "MoneyManager.Admin.Users";
var adminSecret = Environment.GetEnvironmentVariable("ADMIN_AUTH_SECRET")
    ?? builder.Configuration["AdminAuth:SecretKey"]
    ?? throw new InvalidOperationException("AdminAuth SecretKey não configurada. Defina a variável de ambiente ADMIN_AUTH_SECRET.");

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(adminSecret)),
            ValidateIssuer = true,
            ValidIssuer = adminIssuer,
            ValidateAudience = true,
            ValidAudience = adminAudience,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.Zero
        };
    });

builder.Services.AddAuthorization(options =>
{
    options.AddPolicy(AdminPolicies.Viewer, policy =>
        policy.RequireRole(AdminRoles.Viewer, AdminRoles.Operator, AdminRoles.Admin));

    options.AddPolicy(AdminPolicies.Operator, policy =>
        policy.RequireRole(AdminRoles.Operator, AdminRoles.Admin));

    options.AddPolicy(AdminPolicies.Admin, policy =>
        policy.RequireRole(AdminRoles.Admin));
});

var allowedOrigins = builder.Configuration
    .GetSection("AdminCors:AllowedOrigins")
    .Get<string[]>()
    ?? Array.Empty<string>();

var envOriginsRaw = Environment.GetEnvironmentVariable("ADMIN_PORTAL_ALLOWED_ORIGINS");
if (!string.IsNullOrWhiteSpace(envOriginsRaw))
{
    var envOrigins = envOriginsRaw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    allowedOrigins = allowedOrigins.Concat(envOrigins).Distinct().ToArray();
}

if (allowedOrigins.Length == 0)
    throw new InvalidOperationException(
        "AdminCors AllowedOrigins não configurado. Defina ADMIN_PORTAL_ALLOWED_ORIGINS ou AdminCors:AllowedOrigins.");

builder.Services.AddCors(options =>
{
    options.AddPolicy("AdminPortal", policy =>
    {
        policy.WithOrigins(allowedOrigins)
            .WithMethods("GET", "POST", "PUT", "DELETE", "OPTIONS")
            .WithHeaders("Content-Type", "Authorization");
    });
});

builder.Services.Configure<Microsoft.AspNetCore.Builder.ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedFor |
                               Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedProto;
    options.KnownNetworks.Clear();
    options.KnownProxies.Clear();
});

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new Microsoft.OpenApi.Models.OpenApiInfo
    {
        Title = "MoneyManager Admin API",
        Version = "v1",
        Description = "API administrativa para operacoes e observabilidade"
    });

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
            Array.Empty<string>()
        }
    });
});

var app = builder.Build();

// Verificação das variáveis de ambiente: problema crítico interrompe a subida; o restante deixa o
// serviço "degraded" (log de erro na subida, ProcessLog na observabilidade e status no /health)
var environmentReport = EnvironmentValidator.Validate(
    "MoneyManager.Api.Backoffice", app.Configuration, EnvironmentRequirements.BackofficeApi);
EnvironmentValidator.ReportOrThrow(environmentReport, app.Services, failOnCritical: !app.Environment.IsDevelopment());

app.UseForwardedHeaders();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger(c =>
    {
        c.PreSerializeFilters.Add((swagger, httpReq) =>
        {
            if (httpReq.Headers.ContainsKey("X-Forwarded-Proto"))
            {
                swagger.Servers =
                [
                    new Microsoft.OpenApi.Models.OpenApiServer { Url = $"https://{httpReq.Host.Value}" }
                ];
            }
        });
    });

    app.UseSwaggerUI(c =>
    {
        c.SwaggerEndpoint("/swagger/v1/swagger.json", "MoneyManager Admin API v1");
    });
}

app.UseCors("AdminPortal");

// Log estruturado por request — identificação do operador é adicionada no finally,
// após a autenticação preencher os claims.
app.UseMiddleware<MoneyManager.Api.Administration.Middlewares.RequestLoggingMiddleware>();

app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health", () => Results.Ok(new
{
    status = environmentReport.Status,
    service = "MoneyManager.Api.Administration",
    timestamp = DateTime.UtcNow,
    environment = app.Environment.EnvironmentName,
    environmentVariables = environmentReport.ToHealthPayload()
}));

app.MapControllers();

app.MapGet("/", () => Results.Ok(new { status = "healthy" }));

// Seed legal documents on startup
var documentSeeder = app.Services.GetRequiredService<MoneyManager.Api.Administration.Services.DocumentSeeder>();
await documentSeeder.SeedAsync();

// Templates de e-mail padrão que ainda não existirem
await app.Services.GetRequiredService<MoneyManager.Api.Administration.Services.EmailTemplateSeeder>().SeedAsync();

app.Run();

// Stub de IPaymentGateway para o contexto admin — o Backoffice nunca invoca métodos de pagamento.
// Satisfaz o DI sem exigir credenciais Efí Bank no servidor administrativo.
file sealed class NullPaymentGateway : MoneyManager.Application.Services.IPaymentGateway
{
    public string ProviderName => "none";
    public Task<MoneyManager.Application.Services.CreateSubscriptionGatewayResult> CreateSubscriptionAsync(MoneyManager.Application.Services.CreateSubscriptionGatewayRequest request) => throw new NotSupportedException();
    public Task CancelSubscriptionAsync(string externalSubscriptionId) => throw new NotSupportedException();
    public Task<MoneyManager.Application.Services.WebhookValidationResult> ValidateAndParseWebhookAsync(string rawPayload, IDictionary<string, string> headers) => throw new NotSupportedException();
}
