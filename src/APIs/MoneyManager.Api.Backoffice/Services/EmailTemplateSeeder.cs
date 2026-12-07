using MoneyManager.Application.Services;

namespace MoneyManager.Api.Administration.Services;

/// <summary>
/// Cria na subida da API Backoffice os templates de e-mail padrão que ainda não existirem (padrão do
/// <see cref="DocumentSeeder"/>). Template existente nunca é sobrescrito. Se o banco falhar, a API
/// sobe mesmo assim: o Worker usa o padrão do código enquanto o template não existir.
/// </summary>
public sealed class EmailTemplateSeeder
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<EmailTemplateSeeder> _logger;

    public EmailTemplateSeeder(IServiceScopeFactory scopeFactory, ILogger<EmailTemplateSeeder> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    public async Task SeedAsync()
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var templates = scope.ServiceProvider.GetRequiredService<IEmailTemplateAdminService>();
            var created = await templates.EnsureDefaultsAsync();

            _logger.LogInformation("Templates de e-mail verificados na subida: {Created} padrão(ões) criado(s)", created);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Falha ao criar os templates de e-mail padrão; o envio usa os padrões do código");
        }
    }
}
