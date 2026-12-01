using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MoneyManager.Application.Services.Assistant;
using MoneyManager.Infrastructure.Services.AI;
using Xunit;

namespace MoneyManager.Tests.Infrastructure.Services;

/// <summary>
/// Cliente do modelo do assistente testado no nível do protocolo HTTP da Anthropic, com a resposta
/// em streaming (Server-Sent Events) simulada.
/// </summary>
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

    private static readonly string ErrorBody = "{\"type\":\"error\",\"error\":{\"type\":\"api_error\",\"message\":\"falha\"}}";

    // --- Montagem da resposta em SSE ---

    private abstract record Part;
    private sealed record TextPart(params string[] Chunks) : Part;
    private sealed record ThinkingPart(string Thinking, string Signature) : Part;
    private sealed record ToolPart(string Id, string Name, object? Input) : Part;

    private static string Event(string type, object data)
        => $"event: {type}\ndata: {JsonSerializer.Serialize(data)}\n\n";

    /// <summary>
    /// Resposta em streaming como a API envia: message_start, blocos (start, deltas, stop),
    /// message_delta com motivo de parada e tokens de saída e message_stop.
    /// </summary>
    private static string Sse(
        Part[] parts,
        string stopReason = "end_turn",
        int input = 10,
        int output = 5,
        int cacheWrite = 0,
        int cacheRead = 0,
        bool complete = true)
    {
        var sse = new StringBuilder();
        sse.Append(Event("message_start", new
        {
            type = "message_start",
            message = new
            {
                id = "msg_1",
                type = "message",
                role = "assistant",
                model = Model,
                content = Array.Empty<object>(),
                stop_reason = (string?)null,
                stop_sequence = (string?)null,
                usage = new
                {
                    input_tokens = input,
                    output_tokens = 1,
                    cache_creation_input_tokens = cacheWrite,
                    cache_read_input_tokens = cacheRead
                }
            }
        }));

        for (var index = 0; index < parts.Length; index++)
        {
            switch (parts[index])
            {
                case TextPart text:
                    sse.Append(Event("content_block_start", new { type = "content_block_start", index, content_block = new { type = "text", text = "" } }));
                    foreach (var chunk in text.Chunks)
                        sse.Append(Event("content_block_delta", new { type = "content_block_delta", index, delta = new { type = "text_delta", text = chunk } }));
                    break;
                case ThinkingPart thinking:
                    sse.Append(Event("content_block_start", new { type = "content_block_start", index, content_block = new { type = "thinking", thinking = "", signature = "" } }));
                    sse.Append(Event("content_block_delta", new { type = "content_block_delta", index, delta = new { type = "thinking_delta", thinking = thinking.Thinking } }));
                    sse.Append(Event("content_block_delta", new { type = "content_block_delta", index, delta = new { type = "signature_delta", signature = thinking.Signature } }));
                    break;
                case ToolPart tool:
                    sse.Append(Event("content_block_start", new { type = "content_block_start", index, content_block = new { type = "tool_use", id = tool.Id, name = tool.Name, input = new { } } }));
                    if (tool.Input is not null)
                    {
                        // O JSON dos argumentos chega em partes
                        var json = JsonSerializer.Serialize(tool.Input);
                        var middle = json.Length / 2;
                        sse.Append(Event("content_block_delta", new { type = "content_block_delta", index, delta = new { type = "input_json_delta", partial_json = json[..middle] } }));
                        sse.Append(Event("content_block_delta", new { type = "content_block_delta", index, delta = new { type = "input_json_delta", partial_json = json[middle..] } }));
                    }
                    break;
            }

            sse.Append(Event("content_block_stop", new { type = "content_block_stop", index }));
        }

        if (!complete)
            return sse.ToString();

        sse.Append(Event("message_delta", new
        {
            type = "message_delta",
            delta = new { stop_reason = stopReason, stop_sequence = (string?)null },
            usage = new { output_tokens = output }
        }));
        sse.Append(Event("message_stop", new { type = "message_stop" }));
        return sse.ToString();
    }

    private static string TextSse(string text, string stopReason = "end_turn")
        => Sse([new TextPart(text)], stopReason);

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

    /// <summary>Chama o cliente guardando os trechos de texto recebidos.</summary>
    private static async Task<(LlmResponse Response, List<string> Chunks)> StreamAsync(
        ILlmClient client,
        LlmRequest? request = null,
        CancellationToken cancellationToken = default)
    {
        var chunks = new List<string>();
        var response = await client.StreamAsync(
            request ?? Request(),
            (chunk, _) =>
            {
                chunks.Add(chunk);
                return Task.CompletedTask;
            },
            cancellationToken);
        return (response, chunks);
    }

    // --- Requisição ---

    [Fact]
    public async Task StreamAsync_ShouldSendStreamToolsSystemCacheAndLowEffort()
    {
        // Arrange
        var handler = new ScriptedHandler((HttpStatusCode.OK, TextSse("ok")));
        var client = CreateClient(handler);

        // Act
        await StreamAsync(client);

        // Assert
        using var document = JsonDocument.Parse(handler.Bodies.Single());
        var root = document.RootElement;
        Assert.Equal(Model, root.GetProperty("model").GetString());
        Assert.Equal(1024, root.GetProperty("max_tokens").GetInt32());
        Assert.True(root.GetProperty("stream").GetBoolean());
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
    public async Task StreamAsync_ShouldSendToolUseThinkingAndToolResultsBack()
    {
        // Arrange
        var handler = new ScriptedHandler((HttpStatusCode.OK, TextSse("ok")));
        var client = CreateClient(handler);
        var input = JsonSerializer.SerializeToElement(new { dataInicio = "2026-10-01" });

        // Act
        await StreamAsync(client, Request(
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
            ])));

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
    public async Task StreamAsync_ShouldDeliverTextChunksInOrderAndReturnFullText()
    {
        // Arrange
        var client = CreateClient(new ScriptedHandler((HttpStatusCode.OK, Sse([new TextPart("Você ", "gastou ", "R$ 10,00.")]))));

        // Act
        var (response, chunks) = await StreamAsync(client);

        // Assert
        Assert.Equal(["Você ", "gastou ", "R$ 10,00."], chunks);
        Assert.Equal("Você gastou R$ 10,00.", Assert.IsType<LlmTextBlock>(Assert.Single(response.Content)).Text);
        Assert.Equal(LlmStopReason.EndTurn, response.StopReason);
    }

    [Fact]
    public async Task StreamAsync_WithToolUse_ShouldAccumulateBlocksStopReasonAndUsageWithCache()
    {
        // Arrange
        var body = Sse(
        [
            new ThinkingPart("Preciso buscar.", "sig-123"),
            new TextPart("Consultando."),
            new ToolPart("toolu_9", "buscar_transacoes", new { dataInicio = "2026-10-01", limite = 5 }),
            new ToolPart("toolu_10", "saldo_contas", null)
        ], "tool_use", input: 100, output: 40, cacheWrite: 2000, cacheRead: 3000);
        var client = CreateClient(new ScriptedHandler((HttpStatusCode.OK, body)));

        // Act
        var (response, chunks) = await StreamAsync(client);

        // Assert
        Assert.Equal(LlmStopReason.ToolUse, response.StopReason);
        Assert.Equal("tool_use", response.RawStopReason);
        var thinking = Assert.IsType<LlmThinkingBlock>(response.Content[0]);
        Assert.Equal("Preciso buscar.", thinking.Thinking);
        Assert.Equal("sig-123", thinking.Signature);
        Assert.Equal("Consultando.", Assert.IsType<LlmTextBlock>(response.Content[1]).Text);
        var toolUse = Assert.IsType<LlmToolUseBlock>(response.Content[2]);
        Assert.Equal("toolu_9", toolUse.Id);
        Assert.Equal("buscar_transacoes", toolUse.Name);
        Assert.Equal(5, toolUse.Input.GetProperty("limite").GetInt32());
        var noArguments = Assert.IsType<LlmToolUseBlock>(response.Content[3]);
        Assert.Equal(JsonValueKind.Object, noArguments.Input.ValueKind);
        Assert.Empty(noArguments.Input.EnumerateObject());
        Assert.Equal(new AssistantTokenUsage(100, 40, 2000, 3000), response.Usage);
        // Só texto vai ao cliente: raciocínio e argumentos de ferramenta não
        Assert.Equal(["Consultando."], chunks);
    }

    [Theory]
    [InlineData("end_turn", LlmStopReason.EndTurn)]
    [InlineData("max_tokens", LlmStopReason.MaxTokens)]
    [InlineData("refusal", LlmStopReason.Refusal)]
    [InlineData("pause_turn", LlmStopReason.Other)]
    public async Task StreamAsync_ShouldMapStopReasons(string raw, LlmStopReason expected)
    {
        // Arrange
        var client = CreateClient(new ScriptedHandler((HttpStatusCode.OK, TextSse("x", raw))));

        // Act
        var (response, _) = await StreamAsync(client);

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
    public async Task StreamAsync_WhenProviderFails_ShouldThrowLlmExceptionWithCode(HttpStatusCode status, string expectedCode)
    {
        // Arrange
        var client = CreateClient(new ScriptedHandler((status, ErrorBody)));

        // Act
        var exception = await Assert.ThrowsAsync<LlmException>(() => StreamAsync(client));

        // Assert
        Assert.Equal(expectedCode, exception.ErrorCode);
        Assert.DoesNotContain("falha", exception.Message);
    }

    [Fact]
    public async Task StreamAsync_WhenNetworkFails_ShouldThrowUnavailable()
    {
        // Arrange
        var client = CreateClient(new ScriptedHandler(new HttpRequestException("conexão recusada")));

        // Act
        var exception = await Assert.ThrowsAsync<LlmException>(() => StreamAsync(client));

        // Assert
        Assert.Equal(LlmErrorCodes.Unavailable, exception.ErrorCode);
    }

    [Theory]
    [InlineData("overloaded_error", LlmErrorCodes.Unavailable)]
    [InlineData("rate_limit_error", LlmErrorCodes.RateLimited)]
    [InlineData("invalid_request_error", LlmErrorCodes.Rejected)]
    public async Task StreamAsync_WhenErrorEventArrivesMidStream_ShouldNotRetryNorRepeatText(string errorType, string expectedCode)
    {
        // Arrange: o texto começou a chegar e o provedor envia um evento de erro
        var body = Sse([new TextPart("Você gastou")], complete: false)
                   + Event("error", new { type = "error", error = new { type = errorType, message = "sobrecarga" } });
        var handler = new ScriptedHandler((HttpStatusCode.OK, body), (HttpStatusCode.OK, TextSse("não deveria repetir")));
        var client = CreateClient(handler, maxRetries: 2);
        var chunks = new List<string>();

        // Act
        var exception = await Assert.ThrowsAsync<LlmException>(() => client.StreamAsync(Request(), (chunk, _) =>
        {
            chunks.Add(chunk);
            return Task.CompletedTask;
        }, CancellationToken.None));

        // Assert: depois do primeiro evento não há nova tentativa, então nada se repete
        Assert.Equal(expectedCode, exception.ErrorCode);
        Assert.Equal(1, handler.CallCount);
        Assert.Equal(["Você gastou"], chunks);
    }

    [Fact]
    public async Task StreamAsync_WhenStreamEndsWithoutMessageStop_ShouldThrowUnavailable()
    {
        // Arrange
        var client = CreateClient(new ScriptedHandler((HttpStatusCode.OK, Sse([new TextPart("Você gas")], complete: false))));

        // Act
        var exception = await Assert.ThrowsAsync<LlmException>(() => StreamAsync(client));

        // Assert
        Assert.Equal(LlmErrorCodes.Unavailable, exception.ErrorCode);
    }

    [Fact]
    public async Task StreamAsync_WhenEventIsUnreadable_ShouldThrowInvalidResponse()
    {
        // Arrange
        var client = CreateClient(new ScriptedHandler((HttpStatusCode.OK, "event: message_start\ndata: {isto não é json\n\n")));

        // Act
        var exception = await Assert.ThrowsAsync<LlmException>(() => StreamAsync(client));

        // Assert
        Assert.Equal(LlmErrorCodes.InvalidResponse, exception.ErrorCode);
    }

    [Fact]
    public async Task StreamAsync_WhenToolArgumentsAreMalformed_ShouldThrowInvalidResponse()
    {
        // Arrange: o JSON dos argumentos montado pelos deltas não fecha
        var body = Sse([new ToolPart("toolu_1", "buscar_transacoes", null)], "tool_use")
            .Replace(
                Event("content_block_stop", new { type = "content_block_stop", index = 0 }),
                Event("content_block_delta", new { type = "content_block_delta", index = 0, delta = new { type = "input_json_delta", partial_json = "{\"dataInicio\":" } })
                + Event("content_block_stop", new { type = "content_block_stop", index = 0 }));
        var client = CreateClient(new ScriptedHandler((HttpStatusCode.OK, body)));

        // Act
        var exception = await Assert.ThrowsAsync<LlmException>(() => StreamAsync(client));

        // Assert
        Assert.Equal(LlmErrorCodes.InvalidResponse, exception.ErrorCode);
    }

    [Fact]
    public async Task StreamAsync_WhenCancelled_ShouldPropagateCancellation()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var client = CreateClient(new ScriptedHandler((HttpStatusCode.OK, TextSse("ok"))));

        // Act & Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => StreamAsync(client, cancellationToken: cancellation.Token));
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
    public async Task AssistantClient_WhenProviderRecoversBeforeStreaming_ShouldRetryAndDeliverTextOnce(HttpStatusCode status)
    {
        // Arrange
        var assistantHandler = new ScriptedHandler((status, ErrorBody), (HttpStatusCode.OK, TextSse("ok")));
        using var provider = BuildProvider(assistantHandler, new ScriptedHandler(), maxRetries: 2);
        using var scope = provider.CreateScope();
        var client = scope.ServiceProvider.GetRequiredService<ILlmClient>();

        // Act
        var (response, chunks) = await StreamAsync(client);

        // Assert
        Assert.Equal(2, assistantHandler.CallCount);
        Assert.Equal(["ok"], chunks);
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
        var exception = await Assert.ThrowsAsync<LlmException>(() => StreamAsync(client));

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

            var mediaType = _last.Body.StartsWith("event:", StringComparison.Ordinal) ? "text/event-stream" : "application/json";
            var response = new HttpResponseMessage(_last.Status)
            {
                Content = new StringContent(_last.Body, Encoding.UTF8, mediaType)
            };
            // Espera curta entre tentativas, para o teste não depender do recuo padrão do SDK
            response.Headers.TryAddWithoutValidation("retry-after-ms", "10");
            return response;
        }
    }
}
