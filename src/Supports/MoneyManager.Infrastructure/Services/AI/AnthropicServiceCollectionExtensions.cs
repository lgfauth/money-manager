using Anthropic;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MoneyManager.Application.Services.Assistant;
using MoneyManager.Infrastructure.Configuration;

namespace MoneyManager.Infrastructure.Services.AI;

/// <summary>
/// Configuração da Anthropic já tratada: chave sem placeholder e modelo com padrão. Lida de
/// <c>Anthropic:ApiKey</c> e <c>Anthropic:Model</c>, compartilhados pela API e pelo Worker.
/// </summary>
public sealed class AnthropicSettings
{
    public const string DefaultModel = "claude-haiku-5-5";

    public AnthropicSettings(string? apiKey, string? model)
    {
        // Placeholder do appsettings ("${Anthropic__ApiKey}") = variável não definida no serviço
        ApiKey = EnvironmentValidator.IsPlaceholder(apiKey) ? string.Empty : apiKey!;
        Model = model ?? DefaultModel;
    }

    /// <summary>Chave da API, ou vazia quando não configurada.</summary>
    public string ApiKey { get; }

    /// <summary>Modelo padrão das chamadas.</summary>
    public string Model { get; }

    /// <summary>False quando a chave está ausente, vazia ou com placeholder: o serviço não deve chamar a API.</summary>
    public bool IsConfigured => ApiKey.Length > 0;

    public static AnthropicSettings FromConfiguration(IConfiguration configuration)
        => new(configuration["Anthropic:ApiKey"], configuration["Anthropic:Model"]);
}

/// <summary>
/// Ponto único de registro do cliente do SDK oficial da Anthropic, usado pela API Operacional e
/// pelo Worker. Toda chamada à Anthropic passa por este cliente.
/// </summary>
public static class AnthropicServiceCollectionExtensions
{
    /// <summary>Nome do HttpClient do IHttpClientFactory usado pelo SDK.</summary>
    public const string HttpClientName = "anthropic";

    /// <summary>
    /// Registra o HttpClient "anthropic" com o tempo limite informado, a configuração tratada
    /// (<see cref="AnthropicSettings"/>) e o cliente do SDK (<see cref="IAnthropicClient"/>), criado sobre
    /// esse HttpClient, com a chave de <c>Anthropic:ApiKey</c> e sem novas tentativas automáticas.
    /// </summary>
    /// <param name="timeout">Tempo limite de cada requisição, aplicado ao HttpClient e ao SDK.</param>
    public static IServiceCollection AddAnthropicClient(this IServiceCollection services, TimeSpan timeout)
    {
        services.AddHttpClient(HttpClientName, client => client.Timeout = timeout);

        services.TryAddSingleton(sp => AnthropicSettings.FromConfiguration(sp.GetRequiredService<IConfiguration>()));

        // Scoped: cada escopo pega um HttpClient novo da factory (rotação dos handlers) e o descarta no fim
        services.TryAddScoped<IAnthropicClient>(sp => CreateClient(
            sp.GetRequiredService<IHttpClientFactory>().CreateClient(HttpClientName),
            sp.GetRequiredService<AnthropicSettings>(),
            timeout));

        return services;
    }

    /// <summary>Nome do HttpClient do assistente, separado do usado por comprovante e fatura.</summary>
    public const string AssistantHttpClientName = "anthropic-assistant";

    /// <summary>
    /// Registra o <see cref="ILlmClient"/> do assistente sobre um cliente do SDK próprio, com
    /// <paramref name="maxRetries"/> novas tentativas automáticas em 429/5xx e erros de conexão. Só o
    /// assistente usa esse cliente: o <see cref="IAnthropicClient"/> de <see cref="AddAnthropicClient"/>
    /// continua sem novas tentativas. As tentativas param quando o tempo total da pergunta acaba,
    /// porque o loop do agente cancela a chamada.
    /// </summary>
    /// <param name="timeout">Tempo limite de cada tentativa, aplicado ao HttpClient e ao SDK.</param>
    public static IServiceCollection AddAnthropicAssistantLlmClient(this IServiceCollection services, int maxRetries, TimeSpan timeout)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxRetries);

        services.AddHttpClient(AssistantHttpClientName, client => client.Timeout = timeout);
        services.TryAddSingleton(sp => AnthropicSettings.FromConfiguration(sp.GetRequiredService<IConfiguration>()));

        services.TryAddScoped<ILlmClient>(sp =>
        {
            var settings = sp.GetRequiredService<AnthropicSettings>();
            var httpClient = sp.GetRequiredService<IHttpClientFactory>().CreateClient(AssistantHttpClientName);
            return new AnthropicLlmClient(CreateClient(httpClient, settings, timeout, maxRetries), settings);
        });

        return services;
    }

    internal static AnthropicClient CreateClient(HttpClient httpClient, AnthropicSettings settings, TimeSpan timeout, int maxRetries = 0)
        => new()
        {
            HttpClient = httpClient,
            // Chave sempre explícita: null impede o SDK de buscar ANTHROPIC_API_KEY, ANTHROPIC_AUTH_TOKEN,
            // perfil local ou federação, para que chave ausente continue significando "serviço não
            // configurado". O SDK 13.x envia a chave como "Authorization: Bearer" (API 2026-10-21).
            ApiKey = settings.IsConfigured ? settings.ApiKey : null,
            AuthToken = null,
            // Comprovante e fatura não repetem a chamada (na fatura quem decide repetir é o Worker);
            // só o cliente do assistente é criado com novas tentativas
            MaxRetries = maxRetries,
            Timeout = timeout
        };
}
