using System.Net;
using System.Text;
using Anthropic;
using Anthropic.Models.Messages;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using MoneyManager.Infrastructure.Services.AI;

namespace MoneyManager.Tests.Infrastructure.Services;

public class AnthropicClientRegistrationTests
{
    private const string SuccessBody =
        "{\"id\":\"msg_1\",\"type\":\"message\",\"role\":\"assistant\",\"model\":\"claude-haiku-5-5\"," +
        "\"content\":[{\"type\":\"text\",\"text\":\"ok\"}],\"stop_reason\":\"end_turn\",\"stop_sequence\":null," +
        "\"usage\":{\"input_tokens\":1,\"output_tokens\":1}}";

    private static ServiceProvider BuildProvider(StubHandler handler, Dictionary<string, string?> settings)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();

        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddAnthropicClient(TimeSpan.FromSeconds(100));
        // Troca só o transporte: o registro real continua sendo exercitado
        services.AddHttpClient(AnthropicServiceCollectionExtensions.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(() => handler);

        return services.BuildServiceProvider();
    }

    private static MessageCreateParams SimpleRequest() => new()
    {
        Model = "claude-haiku-5-5",
        MaxTokens = 16,
        Messages = [new UserMessageParam { Content = "oi" }]
    };

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("${Anthropic__ApiKey}")]
    public void AddAnthropicClient_WhenKeyMissingOrPlaceholder_ShouldBeNotConfiguredAndResolveClient(string? apiKey)
    {
        // Arrange
        var handler = new StubHandler(HttpStatusCode.OK, SuccessBody);
        using var provider = BuildProvider(handler, new() { ["Anthropic:ApiKey"] = apiKey });
        using var scope = provider.CreateScope();

        // Act
        var settings = scope.ServiceProvider.GetRequiredService<AnthropicSettings>();
        var client = scope.ServiceProvider.GetRequiredService<IAnthropicClient>();

        // Assert
        Assert.False(settings.IsConfigured);
        Assert.Equal(string.Empty, settings.ApiKey);
        Assert.NotNull(client);
        Assert.Equal(0, handler.CallCount);
    }

    [Fact]
    public void AddAnthropicClient_WhenModelMissing_ShouldUseHaikuAsDefault()
    {
        // Arrange
        var handler = new StubHandler(HttpStatusCode.OK, SuccessBody);
        using var provider = BuildProvider(handler, new() { ["Anthropic:ApiKey"] = "test-key" });

        // Act
        var settings = provider.GetRequiredService<AnthropicSettings>();

        // Assert
        Assert.True(settings.IsConfigured);
        Assert.Equal("claude-haiku-5-5", settings.Model);
    }

    [Fact]
    public void AddAnthropicClient_WhenModelConfigured_ShouldUseConfiguredModel()
    {
        // Arrange
        var handler = new StubHandler(HttpStatusCode.OK, SuccessBody);
        using var provider = BuildProvider(handler, new()
        {
            ["Anthropic:ApiKey"] = "test-key",
            ["Anthropic:Model"] = "claude-sonnet-5-5"
        });

        // Act
        var settings = provider.GetRequiredService<AnthropicSettings>();

        // Assert
        Assert.Equal("claude-sonnet-5-5", settings.Model);
    }

    [Fact]
    public async Task Client_WithValidKey_ShouldSendKeyInAuthorizationHeaderThroughFactoryHttpClient()
    {
        // Arrange
        var handler = new StubHandler(HttpStatusCode.OK, SuccessBody);
        using var provider = BuildProvider(handler, new() { ["Anthropic:ApiKey"] = "test-key" });
        using var scope = provider.CreateScope();
        var client = scope.ServiceProvider.GetRequiredService<IAnthropicClient>();

        // Act
        var message = await client.Messages.Create(SimpleRequest());

        // Assert
        Assert.Equal(1, handler.CallCount);
        // O SDK 13.x envia a chave da API como "Authorization: Bearer" (não mais "x-api-key")
        Assert.Equal("Bearer test-key", handler.LastAuthorizationHeader);
        Assert.Equal("ok", message.Content.Select(b => b.Value).OfType<TextBlock>().Single().Text);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task Client_WhenApiReturnsRetryableStatus_ShouldSendSingleRequest(HttpStatusCode status)
    {
        // Arrange
        var errorBody = "{\"type\":\"error\",\"error\":{\"type\":\"api_error\",\"message\":\"falha\"}}";
        var handler = new StubHandler(status, errorBody);
        using var provider = BuildProvider(handler, new() { ["Anthropic:ApiKey"] = "test-key" });
        using var scope = provider.CreateScope();
        var client = scope.ServiceProvider.GetRequiredService<IAnthropicClient>();

        // Act
        var exception = await Record.ExceptionAsync(() => client.Messages.Create(SimpleRequest()));

        // Assert
        Assert.NotNull(exception);
        Assert.Equal(1, handler.CallCount);
    }

    [Theory]
    [InlineData("ANTHROPIC_API_KEY")]
    [InlineData("ANTHROPIC_AUTH_TOKEN")]
    public async Task Client_WhenKeyNotConfigured_ShouldNotUseCredentialFromEnvironment(string variable)
    {
        // Arrange
        const string environmentKey = "env-key-que-nao-pode-ser-usada";
        var previous = Environment.GetEnvironmentVariable(variable);
        Environment.SetEnvironmentVariable(variable, environmentKey);
        try
        {
            var handler = new StubHandler(HttpStatusCode.OK, SuccessBody);
            using var provider = BuildProvider(handler, new() { ["Anthropic:ApiKey"] = "${Anthropic__ApiKey}" });
            using var scope = provider.CreateScope();
            var client = scope.ServiceProvider.GetRequiredService<IAnthropicClient>();

            // Act
            await Record.ExceptionAsync(() => client.Messages.Create(SimpleRequest()));

            // Assert
            Assert.DoesNotContain(handler.AllHeaderValues, value => value.Contains(environmentKey, StringComparison.Ordinal));
            Assert.Null(handler.LastAuthorizationHeader);
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable, previous);
        }
    }

    private sealed class StubHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public int CallCount { get; private set; }
        public string? LastAuthorizationHeader { get; private set; }
        public List<string> AllHeaderValues { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            CallCount++;
            LastAuthorizationHeader = request.Headers.Authorization?.ToString();
            AllHeaderValues.AddRange(request.Headers.SelectMany(h => h.Value));
            return Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            });
        }
    }
}
