using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MoneyManager.Application.Services.Assistant;
using MoneyManager.Infrastructure.Services.AI;
using Xunit;

namespace MoneyManager.Tests.Infrastructure.Services;

/// <summary>Cliente do modelo do assistente testado no nível do protocolo HTTP da Anthropic.</summary>
public class AnthropicLlmClientTests
{
    private const string Model = "claude-haiku-5-5";

    private static readonly JsonElement SearchSchema = JsonSerializer.SerializeToElement(new
    {
        type = "object",
        properties = new { dataInicio = new { type = "string" } },
        required = new[] { "dataInicio" },
        additionalProperties = false
    });

    private static readonly JsonElement EmptySchema = JsonSerializer.SerializeToElement(new
    {
        type = "object",
        properties = new { },
        additionalProperties = false
    });

    private static string MessageBody(object[] content, string stopReason, int input = 10, int output = 5, int cacheWrite = 0, int cacheRead = 0)
        => JsonSerializer.Serialize(new
        {
            id = "msg_1",
            type = "message",
            role = "assistant",
            model = Model,
            content,
            stop_reason = stopReason,
            stop_sequence = (string?)null,
            usage = new
            {
                input_tokens = input,
                output_tokens = output,
                cache_creation_input_tokens = cacheWrite,
                cache_read_input_tokens = cacheRead
            }
        });

    private static string TextBody(string text, string stopReason = "end_turn")
        => MessageBody([new { type = "text", text }], stopReason);

    private static readonly string ErrorBody = "{\"type\":\"error\",\"error\":{\"type\":\"api_error\",\"message\":\"falha\"}}";

    private static AnthropicLlmClient CreateClient(ScriptedHandler handler, int maxRetries = 0, string? apiKey = "test-key")
    {
        var settings = new AnthropicSettings(apiKey, Model);
        var client = AnthropicServiceCollectionExtensions.CreateClient(new HttpClient(handler), settings, TimeSpan.FromSeconds(30), maxRetries);
        return new AnthropicLlmClient(client, settings);
    }

    private static LlmRequest Request(params LlmMessage[] messages) => new(
        Model,
        "Prompt estável",
        "Data atual: 2026-12-01",
        [
            new AssistantToolDefinition("buscar_transacoes", "Busca transações", SearchSchema),
            new AssistantToolDefinition("saldo_contas", "Saldo das contas", EmptySchema)
        ],
        messages.Length == 0 ? [LlmMessage.UserText("Quanto gastei?")] : messages,
        1024);

    // --- Requisição ---

    [Fact]
    public async Task CompleteAsync_ShouldSendToolsSystemCacheAndLowEffort()
    {
        // Arrange
        var handler = new ScriptedHandler((HttpStatusCode.OK, TextBody("ok")));
        var client = CreateClient(handler);

        // Act
        await client.CompleteAsync(Request(), CancellationToken.None);

        // Assert
        using var document = JsonDocument.Parse(handler.Bodies.Single());
        var root = document.RootElement;
        Assert.Equal(Model, root.GetProperty("model").GetString());
        Assert.Equal(1024, root.GetProperty("max_tokens").GetInt32());
        Assert.False(root.TryGetProperty("stream", out var stream) && stream.GetBoolean());
        Assert.False(root.TryGetProperty("thinking", out _));
        Assert.Equal("low", root.GetProperty("output_config").GetProperty("effort").GetString());
        Assert.Equal("ephemeral", root.GetProperty("cache_control").GetProperty("type").GetString());

        var system = root.GetProperty("system");
        Assert.Equal(2, system.GetArrayLength());
        Assert.Equal("Prompt estável", system[0].GetProperty("text").GetString());
        Assert.Equal("ephemeral", system[0].GetProperty("cache_control").GetProperty("type").GetString());
        Assert.Equal("Data atual: 2026-12-01", system[1].GetProperty("text").GetString());
        Assert.False(HasValue(system[1], "cache_control"));

        var tools = root.GetProperty("tools");
        Assert.Equal("buscar_transacoes", tools[0].GetProperty("name").GetString());
        Assert.False(tools[0].TryGetProperty("cache_control", out _));
        var schema = tools[0].GetProperty("input_schema");
        Assert.Equal("object", schema.GetProperty("type").GetString());
        Assert.False(schema.GetProperty("additionalProperties").GetBoolean());
        Assert.Equal("dataInicio", schema.GetProperty("required")[0].GetString());
        Assert.Equal("ephemeral", tools[1].GetProperty("cache_control").GetProperty("type").GetString());
        Assert.Equal("Bearer test-key", handler.LastAuthorization);
    }

    [Fact]
    public async Task CompleteAsync_ShouldSendToolUseThinkingAndToolResultsBack()
    {
        // Arrange
        var handler = new ScriptedHandler((HttpStatusCode.OK, TextBody("ok")));
        var client = CreateClient(handler);
        var input = JsonSerializer.SerializeToElement(new { dataInicio = "2026-10-01" });

        // Act
        await client.CompleteAsync(Request(
            LlmMessage.UserText("Quanto gastei?"),
            new LlmMessage(LlmRole.Assistant,
            [
                new LlmThinkingBlock("pensando", "assinatura-1"),
                new LlmRedactedThinkingBlock("dados-cifrados"),
                new LlmTextBlock("Vou consultar."),
                new LlmToolUseBlock("toolu_1", "buscar_transacoes", input)
            ]),
            new LlmMessage(LlmRole.User,
            [
                new LlmToolResultBlock("toolu_1", "{\"erro\":\"dataFim ausente\"}", true)
            ])), CancellationToken.None);

        // Assert
        using var document = JsonDocument.Parse(handler.Bodies.Single());
        var messages = document.RootElement.GetProperty("messages");
        Assert.Equal(3, messages.GetArrayLength());

        var assistant = messages[1];
        Assert.Equal("assistant", assistant.GetProperty("role").GetString());
        var blocks = assistant.GetProperty("content");
        Assert.Equal("thinking", blocks[0].GetProperty("type").GetString());
        Assert.Equal("assinatura-1", blocks[0].GetProperty("signature").GetString());
        Assert.Equal("redacted_thinking", blocks[1].GetProperty("type").GetString());
        Assert.Equal("tool_use", blocks[3].GetProperty("type").GetString());
        Assert.Equal("toolu_1", blocks[3].GetProperty("id").GetString());
        Assert.Equal("2026-10-01", blocks[3].GetProperty("input").GetProperty("dataInicio").GetString());

        var result = messages[2].GetProperty("content")[0];
        Assert.Equal("tool_result", result.GetProperty("type").GetString());
        Assert.Equal("toolu_1", result.GetProperty("tool_use_id").GetString());
        Assert.True(result.GetProperty("is_error").GetBoolean());
    }

    // --- Resposta ---

    [Fact]
    public async Task CompleteAsync_WithToolUse_ShouldMapBlocksStopReasonAndUsageWithCache()
    {
        // Arrange
        var body = MessageBody(
        [
            new { type = "thinking", thinking = "", signature = "sig" },
            new { type = "text", text = "Consultando." },
            new { type = "tool_use", id = "toolu_9", name = "buscar_transacoes", input = new { dataInicio = "2026-10-01", limite = 5 } }
        ], "tool_use", input: 100, output: 40, cacheWrite: 2000, cacheRead: 3000);
        var client = CreateClient(new ScriptedHandler((HttpStatusCode.OK, body)));

        // Act
        var response = await client.CompleteAsync(Request(), CancellationToken.None);

        // Assert
        Assert.Equal(LlmStopReason.ToolUse, response.StopReason);
        Assert.Equal("tool_use", response.RawStopReason);
        Assert.IsType<LlmThinkingBlock>(response.Content[0]);
        var toolUse = Assert.IsType<LlmToolUseBlock>(response.Content[2]);
        Assert.Equal("toolu_9", toolUse.Id);
        Assert.Equal(5, toolUse.Input.GetProperty("limite").GetInt32());
        Assert.Equal(new AssistantTokenUsage(100, 40, 2000, 3000), response.Usage);
    }

    [Theory]
    [InlineData("end_turn", LlmStopReason.EndTurn)]
    [InlineData("max_tokens", LlmStopReason.MaxTokens)]
    [InlineData("refusal", LlmStopReason.Refusal)]
    [InlineData("pause_turn", LlmStopReason.Other)]
    public async Task CompleteAsync_ShouldMapStopReasons(string raw, LlmStopReason expected)
    {
        // Arrange
        var client = CreateClient(new ScriptedHandler((HttpStatusCode.OK, TextBody("x", raw))));

        // Act
        var response = await client.CompleteAsync(Request(), CancellationToken.None);

        // Assert
        Assert.Equal(expected, response.StopReason);
    }

    // --- Erros ---

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests, LlmErrorCodes.RateLimited)]
    [InlineData(HttpStatusCode.InternalServerError, LlmErrorCodes.Unavailable)]
    [InlineData((HttpStatusCode)529, LlmErrorCodes.Unavailable)]
    [InlineData(HttpStatusCode.BadRequest, LlmErrorCodes.Rejected)]
    [InlineData(HttpStatusCode.Unauthorized, LlmErrorCodes.Rejected)]
    public async Task CompleteAsync_WhenProviderFails_ShouldThrowLlmExceptionWithCode(HttpStatusCode status, string expectedCode)
    {
        // Arrange
        var client = CreateClient(new ScriptedHandler((status, ErrorBody)));

        // Act
        var exception = await Assert.ThrowsAsync<LlmException>(() => client.CompleteAsync(Request(), CancellationToken.None));

        // Assert
        Assert.Equal(expectedCode, exception.ErrorCode);
        Assert.DoesNotContain("falha", exception.Message);
    }

    [Fact]
    public async Task CompleteAsync_WhenNetworkFails_ShouldThrowUnavailable()
    {
        // Arrange
        var client = CreateClient(new ScriptedHandler(new HttpRequestException("conexão recusada")));

        // Act
        var exception = await Assert.ThrowsAsync<LlmException>(() => client.CompleteAsync(Request(), CancellationToken.None));

        // Assert
        Assert.Equal(LlmErrorCodes.Unavailable, exception.ErrorCode);
    }

    [Fact]
    public async Task CompleteAsync_WhenResponseIsInvalid_ShouldThrowInvalidResponse()
    {
        // Arrange
        var client = CreateClient(new ScriptedHandler((HttpStatusCode.OK, "{\"isto\":\"não é uma mensagem\"}")));

        // Act
        var exception = await Assert.ThrowsAsync<LlmException>(() => client.CompleteAsync(Request(), CancellationToken.None));

        // Assert
        Assert.Equal(LlmErrorCodes.InvalidResponse, exception.ErrorCode);
    }

    [Fact]
    public async Task CompleteAsync_WhenCancelled_ShouldPropagateCancellation()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var client = CreateClient(new ScriptedHandler((HttpStatusCode.OK, TextBody("ok"))));

        // Act & Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.CompleteAsync(Request(), cancellation.Token));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("${Anthropic__ApiKey}", false)]
    [InlineData("test-key", true)]
    public void IsConfigured_ShouldFollowApiKey(string? apiKey, bool expected)
    {
        // Act & Assert
        Assert.Equal(expected, CreateClient(new ScriptedHandler(), apiKey: apiKey).IsConfigured);
    }

    // --- Novas tentativas (registro do cliente do assistente) ---

    private static ServiceProvider BuildProvider(ScriptedHandler assistantHandler, ScriptedHandler defaultHandler, int maxRetries)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Anthropic:ApiKey"] = "test-key" })
            .Build();

        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddAnthropicClient(TimeSpan.FromSeconds(100));
        services.AddAnthropicAssistantLlmClient(maxRetries, TimeSpan.FromSeconds(30));
        // Troca só o transporte: os registros reais continuam sendo exercitados
        services.AddHttpClient(AnthropicServiceCollectionExtensions.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(() => defaultHandler);
        services.AddHttpClient(AnthropicServiceCollectionExtensions.AssistantHttpClientName)
            .ConfigurePrimaryHttpMessageHandler(() => assistantHandler);

        return services.BuildServiceProvider();
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    public async Task AssistantClient_WhenProviderRecovers_ShouldRetryAndSucceed(HttpStatusCode status)
    {
        // Arrange
        var assistantHandler = new ScriptedHandler((status, ErrorBody), (HttpStatusCode.OK, TextBody("ok")));
        using var provider = BuildProvider(assistantHandler, new ScriptedHandler(), maxRetries: 2);
        using var scope = provider.CreateScope();
        var client = scope.ServiceProvider.GetRequiredService<ILlmClient>();

        // Act
        var response = await client.CompleteAsync(Request(), CancellationToken.None);

        // Assert
        Assert.Equal(2, assistantHandler.CallCount);
        Assert.Equal("ok", Assert.IsType<LlmTextBlock>(response.Content.Single()).Text);
    }

    [Fact]
    public async Task AssistantClient_WhenProviderKeepsFailing_ShouldStopAfterMaxRetries()
    {
        // Arrange
        var assistantHandler = new ScriptedHandler((HttpStatusCode.ServiceUnavailable, ErrorBody));
        using var provider = BuildProvider(assistantHandler, new ScriptedHandler(), maxRetries: 2);
        using var scope = provider.CreateScope();
        var client = scope.ServiceProvider.GetRequiredService<ILlmClient>();

        // Act
        var exception = await Assert.ThrowsAsync<LlmException>(() => client.CompleteAsync(Request(), CancellationToken.None));

        // Assert: 1 tentativa + 2 novas
        Assert.Equal(3, assistantHandler.CallCount);
        Assert.Equal(LlmErrorCodes.Unavailable, exception.ErrorCode);
    }

    [Fact]
    public async Task DefaultClient_WithAssistantRegistered_ShouldStillSendSingleRequestOn5xx()
    {
        // Arrange: comprovante e fatura usam o IAnthropicClient padrão, sem novas tentativas
        var defaultHandler = new ScriptedHandler((HttpStatusCode.InternalServerError, ErrorBody));
        using var provider = BuildProvider(new ScriptedHandler(), defaultHandler, maxRetries: 2);
        using var scope = provider.CreateScope();
        var receiptClient = scope.ServiceProvider.GetRequiredService<Anthropic.IAnthropicClient>();

        // Act
        await Record.ExceptionAsync(() => receiptClient.Messages.Create(new Anthropic.Models.Messages.MessageCreateParams
        {
            Model = Model,
            MaxTokens = 16,
            Messages = [new Anthropic.Models.Messages.UserMessageParam { Content = "oi" }]
        }));

        // Assert
        Assert.Equal(1, defaultHandler.CallCount);
    }

    private static bool HasValue(JsonElement element, string property)
        => element.TryGetProperty(property, out var value) && value.ValueKind != JsonValueKind.Null;

    /// <summary>Devolve as respostas na ordem; a última se repete. Sem respostas, devolve 500.</summary>
    private sealed class ScriptedHandler : HttpMessageHandler
    {
        private readonly Queue<(HttpStatusCode Status, string Body)> _responses;
        private readonly Exception? _exception;
        private (HttpStatusCode Status, string Body) _last = (HttpStatusCode.InternalServerError, ErrorBody);

        public ScriptedHandler(params (HttpStatusCode Status, string Body)[] responses)
        {
            _responses = new Queue<(HttpStatusCode, string)>(responses);
        }

        public ScriptedHandler(Exception exception) : this()
        {
            _exception = exception;
        }

        public List<string> Bodies { get; } = [];
        public string? LastAuthorization { get; private set; }
        public int CallCount { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            CallCount++;
            Bodies.Add(request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken));
            LastAuthorization = request.Headers.Authorization?.ToString();

            if (_exception is not null)
                throw _exception;

            if (_responses.Count > 0)
                _last = _responses.Dequeue();

            var response = new HttpResponseMessage(_last.Status)
            {
                Content = new StringContent(_last.Body, Encoding.UTF8, "application/json")
            };
            // Espera curta entre tentativas, para o teste não depender do recuo padrão do SDK
            response.Headers.TryAddWithoutValidation("retry-after-ms", "10");
            return response;
        }
    }
}
