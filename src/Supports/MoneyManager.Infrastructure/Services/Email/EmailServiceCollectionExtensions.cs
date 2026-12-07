using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using MoneyManager.Application.Services.Email;

namespace MoneyManager.Infrastructure.Services.Email;

/// <summary>
/// Registro do envio de e-mail: opções da seção <c>Email</c> (validadas na subida) e o
/// <see cref="IEmailSender"/> do provedor configurado em <c>Email:Provider</c>.
/// </summary>
public static class EmailServiceCollectionExtensions
{
    /// <summary>Nome do HttpClient do Resend.</summary>
    public const string ResendHttpClientName = "resend";

    public static readonly Uri ResendBaseAddress = new("https://api.resend.com/");

    public static readonly TimeSpan ResendTimeout = TimeSpan.FromSeconds(30);

    public static IServiceCollection AddEmailSender(this IServiceCollection services, IConfiguration configuration)
    {
        var section = configuration.GetSection(EmailOptions.SectionName);

        services
            .AddOptions<EmailOptions>()
            .Bind(section)
            // Configuração quebrada (ex.: Resend sem chave) impede a subida em vez de perder e-mails
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<EmailOptions>, EmailOptionsValidation>();

        var options = section.Get<EmailOptions>() ?? new EmailOptions();
        if (options.UsesResend)
        {
            services.AddHttpClient<IEmailSender, ResendEmailSender>(ResendHttpClientName, client =>
            {
                client.BaseAddress = ResendBaseAddress;
                client.Timeout = ResendTimeout;
            });
        }
        else
        {
            services.AddSingleton<IEmailSender, LogEmailSender>();
        }

        return services;
    }
}

/// <summary>Validação das opções de e-mail com as mensagens de <see cref="EmailOptions.GetValidationErrors"/>.</summary>
internal sealed class EmailOptionsValidation : IValidateOptions<EmailOptions>
{
    public ValidateOptionsResult Validate(string? name, EmailOptions options)
    {
        var errors = options.GetValidationErrors();
        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}
