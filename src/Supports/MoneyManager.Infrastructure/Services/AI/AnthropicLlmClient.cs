using System.Net;
using System.Text.Json;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Messages;
using MoneyManager.Application.Services.Assistant;

namespace MoneyManager.Infrastructure.Services.AI;

/// <summary>
/// <see cref="ILlmClient"/> sobre o SDK oficial da Anthropic. Usa um cliente do SDK só do
/// assistente, com novas tentativas em 429/5xx (<c>Assistant:MaxRetries</c>), registrado por
/// <see cref="AnthropicServiceCollectionExtensions.AddAnthropicAssistantLlmClient"/>.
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

    public async Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken cancellationToken)
    {
        var parameters = BuildRequest(request);

        Message message;
        try
        {
            message = await _client.Messages.Create(parameters, cancellationToken);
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
        catch (AnthropicApiException ex)
        {
            throw new LlmException(ClassifyStatus(ex.StatusCode), $"Falha do provedor de IA (status {(int)ex.StatusCode}).", ex);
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

        try
        {
            return MapResponse(message);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new LlmException(LlmErrorCodes.InvalidResponse, "Resposta inválida do provedor de IA.", ex);
        }
    }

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

    private static LlmResponse MapResponse(Message message)
    {
        var content = new List<LlmContentBlock>();
        foreach (var block in message.Content)
        {
            if (block.TryPickText(out var text))
                content.Add(new LlmTextBlock(text.Text));
            else if (block.TryPickThinking(out var thinking))
                content.Add(new LlmThinkingBlock(thinking.Thinking, thinking.Signature));
            else if (block.TryPickRedactedThinking(out var redacted))
                content.Add(new LlmRedactedThinkingBlock(redacted.Data));
            else if (block.TryPickToolUse(out var toolUse))
                content.Add(new LlmToolUseBlock(toolUse.ID, toolUse.Name, JsonSerializer.SerializeToElement(toolUse.Input)));
        }

        var rawStopReason = message.StopReason?.Raw();
        var stopReason = rawStopReason switch
        {
            "end_turn" => LlmStopReason.EndTurn,
            "tool_use" => LlmStopReason.ToolUse,
            "max_tokens" => LlmStopReason.MaxTokens,
            "refusal" => LlmStopReason.Refusal,
            _ => LlmStopReason.Other
        };

        var usage = new AssistantTokenUsage(
            message.Usage.InputTokens,
            message.Usage.OutputTokens,
            message.Usage.CacheCreationInputTokens ?? 0,
            message.Usage.CacheReadInputTokens ?? 0);

        return new LlmResponse(content, stopReason, rawStopReason, usage);
    }
}
