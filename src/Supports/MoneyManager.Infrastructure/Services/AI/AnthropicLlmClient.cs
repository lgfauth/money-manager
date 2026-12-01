using System.Net;
using System.Text;
using System.Text.Json;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Messages;
using MoneyManager.Application.Services.Assistant;

namespace MoneyManager.Infrastructure.Services.AI;

/// <summary>
/// <see cref="ILlmClient"/> sobre o SDK oficial da Anthropic. Usa um cliente do SDK só do
/// assistente, com novas tentativas em 429/5xx (<c>Assistant:MaxRetries</c>), registrado por
/// <see cref="AnthropicServiceCollectionExtensions.AddAnthropicAssistantLlmClient"/>. As chamadas
/// usam streaming (<c>CreateStreaming</c>): os trechos de texto seguem para o cliente do assistente
/// enquanto o modelo escreve.
/// </summary>
public class AnthropicLlmClient : ILlmClient
{
    private readonly IAnthropicClient _client;
    private readonly AnthropicSettings _settings;

    public AnthropicLlmClient(IAnthropicClient client, AnthropicSettings settings)
    {
        _client = client;
        _settings = settings;
    }

    public bool IsConfigured => _settings.IsConfigured;

    public async Task<LlmResponse> StreamAsync(
        LlmRequest request,
        Func<string, CancellationToken, Task> onTextDelta,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(onTextDelta);
        var parameters = BuildRequest(request);
        var accumulator = new StreamAccumulator();

        try
        {
            // As novas tentativas do SDK só valem para a requisição inicial (status 429/5xx ou falha de
            // conexão antes da resposta). Depois que o primeiro evento chega, uma falha encerra a chamada
            // e vira LlmException: nenhum trecho de texto é repetido.
            await foreach (var evt in _client.Messages.CreateStreaming(parameters, cancellationToken).WithCancellation(cancellationToken))
            {
                var text = accumulator.Apply(evt);
                if (!string.IsNullOrEmpty(text))
                    await onTextDelta(text, cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (cancellationToken.IsCancellationRequested)
        {
            // O SDK pode embrulhar o cancelamento; quem cancelou decide o que fazer
            throw new OperationCanceledException("Chamada ao modelo cancelada.", ex, cancellationToken);
        }
        catch (LlmException)
        {
            throw;
        }
        catch (AnthropicApiException ex)
        {
            throw new LlmException(ClassifyStatus(ex.StatusCode), $"Falha do provedor de IA (status {(int)ex.StatusCode}).", ex);
        }
        catch (AnthropicSseException ex)
        {
            // Evento de erro no meio do streaming (ex.: overloaded_error)
            throw new LlmException(ClassifyStreamError(ex.Type?.Raw()), "Falha do provedor de IA durante a resposta.", ex);
        }
        catch (AnthropicInvalidDataException ex)
        {
            throw new LlmException(LlmErrorCodes.InvalidResponse, "Resposta inválida do provedor de IA.", ex);
        }
        catch (Exception ex) when (ex is AnthropicIOException or HttpRequestException or IOException
                                       or OperationCanceledException or TimeoutException)
        {
            // Rede, tempo esgotado do HttpClient ou falha de E/S, já depois das novas tentativas
            throw new LlmException(LlmErrorCodes.Unavailable, "Provedor de IA indisponível.", ex);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            // Evento ou argumento de ferramenta que não pôde ser lido
            throw new LlmException(LlmErrorCodes.InvalidResponse, "Resposta inválida do provedor de IA.", ex);
        }

        // Conexão encerrada antes do fim da mensagem: o SDK termina a leitura sem erro
        if (!accumulator.Completed)
            throw new LlmException(LlmErrorCodes.Unavailable, "A resposta do provedor de IA foi interrompida.");

        try
        {
            return accumulator.ToResponse();
        }
        catch (JsonException ex)
        {
            // Argumentos de ferramenta montados pelos deltas que não formam um JSON válido
            throw new LlmException(LlmErrorCodes.InvalidResponse, "Resposta inválida do provedor de IA.", ex);
        }
    }

    private static string ClassifyStreamError(string? type) => type switch
    {
        "rate_limit_error" => LlmErrorCodes.RateLimited,
        "overloaded_error" or "api_error" or "timeout_error" => LlmErrorCodes.Unavailable,
        _ => LlmErrorCodes.Rejected
    };

    private static string ClassifyStatus(HttpStatusCode status) => (int)status switch
    {
        429 => LlmErrorCodes.RateLimited,
        408 or 409 or >= 500 => LlmErrorCodes.Unavailable,
        _ => LlmErrorCodes.Rejected
    };

    /// <summary>
    /// Monta a requisição. Ordem de renderização do provedor: ferramentas, system e mensagens. O
    /// cache fica na última ferramenta e no prompt estável; o contexto do dia vem depois do ponto
    /// de cache. O cache automático no topo aproveita o histórico entre as voltas do loop.
    /// </summary>
    internal static MessageCreateParams BuildRequest(LlmRequest request)
    {
        var tools = new List<ToolUnion>(request.Tools.Count);
        for (var index = 0; index < request.Tools.Count; index++)
        {
            var definition = request.Tools[index];
            var name = definition.Name;
            var description = definition.Description;
            var schema = InputSchema.FromRawUnchecked(ToDictionary(definition.InputSchema));

            // Só a última ferramenta leva o ponto de cache; nas demais o campo nem é enviado
            tools.Add(index == request.Tools.Count - 1
                ? new Tool { Name = name, Description = description, InputSchema = schema, CacheControl = new CacheControlEphemeral() }
                : new Tool { Name = name, Description = description, InputSchema = schema });
        }

        var system = new List<TextBlockParam>
        {
            new() { Text = request.SystemPrompt, CacheControl = new CacheControlEphemeral() }
        };
        if (!string.IsNullOrWhiteSpace(request.SystemContext))
            system.Add(new TextBlockParam { Text = request.SystemContext });

        return new MessageCreateParams
        {
            Model = request.Model,
            MaxTokens = request.MaxOutputTokens,
            // Raciocínio adaptativo (padrão dos modelos atuais) com esforço baixo: perguntas de chat
            // com ferramentas fixas não ganham com raciocínio longo, que custa tokens e latência
            OutputConfig = new OutputConfig { Effort = Effort.Low },
            CacheControl = new CacheControlEphemeral(),
            System = system,
            Tools = tools,
            Messages = request.Messages.Select(MapMessage).ToList()
        };
    }

    private static Dictionary<string, JsonElement> ToDictionary(JsonElement schema)
        => schema.EnumerateObject().ToDictionary(property => property.Name, property => property.Value.Clone());

    private static MessageParam MapMessage(LlmMessage message)
    {
        var content = message.Content.Select(MapBlock).ToList();
        return message.Role == LlmRole.User
            ? new UserMessageParam { Content = content }
            : new AssistantMessageParam { Content = content };
    }

    private static ContentBlockParam MapBlock(LlmContentBlock block) => block switch
    {
        LlmTextBlock text => new TextBlockParam { Text = text.Text },
        // Raciocínio devolvido sem alteração: o provedor confere a assinatura
        LlmThinkingBlock thinking => new ThinkingBlockParam { Thinking = thinking.Thinking, Signature = thinking.Signature },
        LlmRedactedThinkingBlock redacted => new RedactedThinkingBlockParam { Data = redacted.Data },
        LlmToolUseBlock toolUse => new ToolUseBlockParam
        {
            ID = toolUse.Id,
            Name = toolUse.Name,
            Input = ToDictionary(toolUse.Input)
        },
        LlmToolResultBlock result => new ToolResultBlockParam
        {
            ToolUseID = result.ToolUseId,
            Content = result.Content,
            IsError = result.IsError
        },
        _ => throw new ArgumentOutOfRangeException(nameof(block), block.GetType().Name, "Bloco de conteúdo não suportado.")
    };

    internal static LlmStopReason MapStopReason(string? rawStopReason) => rawStopReason switch
    {
        "end_turn" => LlmStopReason.EndTurn,
        "tool_use" => LlmStopReason.ToolUse,
        "max_tokens" => LlmStopReason.MaxTokens,
        "refusal" => LlmStopReason.Refusal,
        _ => LlmStopReason.Other
    };

    /// <summary>
    /// Monta a mensagem a partir dos eventos do streaming: blocos de texto, raciocínio (com a
    /// assinatura), raciocínio criptografado e pedidos de ferramenta (JSON em partes), além do motivo
    /// de parada e dos tokens. Blocos de outros tipos (ferramentas do servidor) são ignorados.
    /// </summary>
    internal sealed class StreamAccumulator
    {
        private readonly SortedDictionary<long, BlockBuilder> _blocks = new();
        private long _inputTokens;
        private long _outputTokens;
        private long _cacheCreationInputTokens;
        private long _cacheReadInputTokens;
        private string? _rawStopReason;

        public bool Completed { get; private set; }

        /// <summary>Aplica um evento e devolve o trecho de texto da resposta que ele trouxe, se houver.</summary>
        public string? Apply(RawMessageStreamEvent evt)
        {
            if (evt.TryPickStart(out var start))
            {
                var usage = start.Message.Usage;
                _inputTokens = usage.InputTokens;
                _outputTokens = usage.OutputTokens;
                _cacheCreationInputTokens = usage.CacheCreationInputTokens ?? 0;
                _cacheReadInputTokens = usage.CacheReadInputTokens ?? 0;
                return null;
            }

            if (evt.TryPickContentBlockStart(out var blockStart))
            {
                var block = blockStart.ContentBlock;
                if (block.TryPickText(out var text))
                {
                    _blocks[blockStart.Index] = BlockBuilder.ForText(text.Text);
                    return text.Text;
                }

                if (block.TryPickThinking(out var thinking))
                    _blocks[blockStart.Index] = BlockBuilder.ForThinking(thinking.Thinking, thinking.Signature);
                else if (block.TryPickRedactedThinking(out var redacted))
                    _blocks[blockStart.Index] = BlockBuilder.ForRedactedThinking(redacted.Data);
                else if (block.TryPickToolUse(out var toolUse))
                    _blocks[blockStart.Index] = BlockBuilder.ForToolUse(toolUse.ID, toolUse.Name, toolUse.Input);
                return null;
            }

            if (evt.TryPickContentBlockDelta(out var blockDelta))
            {
                if (!_blocks.TryGetValue(blockDelta.Index, out var builder))
                    return null;

                var delta = blockDelta.Delta;
                if (delta.TryPickText(out var textDelta) && builder.Kind == BlockKind.Text)
                {
                    builder.Text.Append(textDelta.Text);
                    return textDelta.Text;
                }

                if (delta.TryPickThinking(out var thinkingDelta))
                    builder.Text.Append(thinkingDelta.Thinking);
                else if (delta.TryPickSignature(out var signatureDelta))
                    builder.Signature = signatureDelta.Signature;
                else if (delta.TryPickInputJson(out var inputDelta))
                    builder.InputJson.Append(inputDelta.PartialJson);
                return null;
            }

            if (evt.TryPickDelta(out var messageDelta))
            {
                if (messageDelta.Delta.StopReason is { } reason)
                    _rawStopReason = reason.Raw();

                // Os tokens do message_delta são acumulados: substituem os do message_start quando vierem
                var usage = messageDelta.Usage;
                _outputTokens = usage.OutputTokens;
                _inputTokens = usage.InputTokens ?? _inputTokens;
                _cacheCreationInputTokens = usage.CacheCreationInputTokens ?? _cacheCreationInputTokens;
                _cacheReadInputTokens = usage.CacheReadInputTokens ?? _cacheReadInputTokens;
                return null;
            }

            if (evt.TryPickStop(out _))
                Completed = true;

            return null;
        }

        public LlmResponse ToResponse()
        {
            var content = _blocks.Values.Select(builder => builder.Build()).ToList();
            var usage = new AssistantTokenUsage(_inputTokens, _outputTokens, _cacheCreationInputTokens, _cacheReadInputTokens);
            return new LlmResponse(content, MapStopReason(_rawStopReason), _rawStopReason, usage);
        }
    }

    internal enum BlockKind
    {
        Text,
        Thinking,
        RedactedThinking,
        ToolUse
    }

    internal sealed class BlockBuilder
    {
        private BlockKind _kind;
        private string _id = string.Empty;
        private string _name = string.Empty;
        private string _data = string.Empty;
        private JsonElement? _initialInput;

        public BlockKind Kind => _kind;
        public StringBuilder Text { get; } = new();
        public StringBuilder InputJson { get; } = new();
        public string Signature { get; set; } = string.Empty;

        public static BlockBuilder ForText(string text)
        {
            var builder = new BlockBuilder { _kind = BlockKind.Text };
            builder.Text.Append(text);
            return builder;
        }

        public static BlockBuilder ForThinking(string thinking, string signature)
        {
            var builder = new BlockBuilder { _kind = BlockKind.Thinking, Signature = signature };
            builder.Text.Append(thinking);
            return builder;
        }

        public static BlockBuilder ForRedactedThinking(string data)
            => new() { _kind = BlockKind.RedactedThinking, _data = data };

        public static BlockBuilder ForToolUse(string id, string name, IReadOnlyDictionary<string, JsonElement>? input)
            => new()
            {
                _kind = BlockKind.ToolUse,
                _id = id,
                _name = name,
                _initialInput = input is { Count: > 0 } ? JsonSerializer.SerializeToElement(input) : null
            };

        public LlmContentBlock Build() => _kind switch
        {
            BlockKind.Text => new LlmTextBlock(Text.ToString()),
            BlockKind.Thinking => new LlmThinkingBlock(Text.ToString(), Signature),
            BlockKind.RedactedThinking => new LlmRedactedThinkingBlock(_data),
            _ => new LlmToolUseBlock(_id, _name, ParseInput())
        };

        /// <summary>Argumentos da ferramenta: o JSON montado pelos deltas, ou objeto vazio sem argumentos.</summary>
        private JsonElement ParseInput()
        {
            var json = InputJson.ToString();
            if (string.IsNullOrWhiteSpace(json))
                return _initialInput ?? EmptyObject();

            using var document = JsonDocument.Parse(json);
            return document.RootElement.Clone();
        }

        private static JsonElement EmptyObject()
        {
            using var document = JsonDocument.Parse("{}");
            return document.RootElement.Clone();
        }
    }
}
