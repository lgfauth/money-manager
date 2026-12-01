using System.Text.Json;

namespace MoneyManager.Application.Services.Assistant;

/// <summary>
/// Cliente do modelo de linguagem usado pelo assistente. O contrato não expõe tipos do SDK do
/// provedor, para que outro provedor possa ser usado sem mudar o loop do agente.
/// </summary>
public interface ILlmClient
{
    /// <summary>Falso quando a chave do provedor não está configurada: o assistente fica indisponível.</summary>
    bool IsConfigured { get; }

    /// <summary>
    /// Faz uma chamada ao modelo em streaming. Cada trecho de texto da resposta é entregue a
    /// <paramref name="onTextDelta"/> assim que chega; a resposta completa (texto, ferramentas
    /// pedidas, raciocínio, motivo de parada e tokens) é devolvida no fim. Novas tentativas em
    /// 429/5xx ficam a cargo da implementação e só acontecem antes de a resposta começar, ou seja,
    /// antes do primeiro trecho: nenhum trecho é entregue duas vezes. Falha final do provedor, inclusive
    /// no meio do streaming, vira <see cref="LlmException"/>; cancelamento é propagado.
    /// </summary>
    Task<LlmResponse> StreamAsync(
        LlmRequest request,
        Func<string, CancellationToken, Task> onTextDelta,
        CancellationToken cancellationToken);
}

/// <summary>Uma chamada ao modelo.</summary>
/// <param name="SystemPrompt">Texto estável (versão ativa do prompt), elegível ao cache de prompt.</param>
/// <param name="SystemContext">Texto que muda a cada pergunta (data, fuso), enviado depois do prompt estável.</param>
public sealed record LlmRequest(
    string Model,
    string SystemPrompt,
    string SystemContext,
    IReadOnlyList<AssistantToolDefinition> Tools,
    IReadOnlyList<LlmMessage> Messages,
    int MaxOutputTokens);

public enum LlmRole
{
    User,
    Assistant
}

public sealed record LlmMessage(LlmRole Role, IReadOnlyList<LlmContentBlock> Content)
{
    public static LlmMessage UserText(string text) => new(LlmRole.User, [new LlmTextBlock(text)]);

    public static LlmMessage AssistantText(string text) => new(LlmRole.Assistant, [new LlmTextBlock(text)]);
}

/// <summary>Bloco de conteúdo de uma mensagem.</summary>
public abstract record LlmContentBlock;

public sealed record LlmTextBlock(string Text) : LlmContentBlock;

/// <summary>Pedido do modelo para executar uma ferramenta.</summary>
public sealed record LlmToolUseBlock(string Id, string Name, JsonElement Input) : LlmContentBlock;

/// <summary>Resultado de uma ferramenta devolvido ao modelo.</summary>
public sealed record LlmToolResultBlock(string ToolUseId, string Content, bool IsError) : LlmContentBlock;

/// <summary>
/// Raciocínio do modelo. É opaco para o assistente: só é devolvido sem alteração nas voltas
/// seguintes do loop, como o provedor exige quando há ferramentas.
/// </summary>
public sealed record LlmThinkingBlock(string Thinking, string Signature) : LlmContentBlock;

/// <summary>Raciocínio criptografado pelo provedor; também devolvido sem alteração.</summary>
public sealed record LlmRedactedThinkingBlock(string Data) : LlmContentBlock;

public enum LlmStopReason
{
    /// <summary>Resposta terminada normalmente.</summary>
    EndTurn,

    /// <summary>O modelo pediu ferramentas.</summary>
    ToolUse,

    /// <summary>Atingiu o teto de tokens de saída: resposta cortada.</summary>
    MaxTokens,

    /// <summary>O provedor recusou responder por política de segurança.</summary>
    Refusal,

    /// <summary>Qualquer outro motivo.</summary>
    Other
}

/// <summary>Resposta de uma chamada ao modelo.</summary>
/// <param name="RawStopReason">Motivo de parada como o provedor informou, para logs.</param>
public sealed record LlmResponse(
    IReadOnlyList<LlmContentBlock> Content,
    LlmStopReason StopReason,
    string? RawStopReason,
    AssistantTokenUsage Usage);

/// <summary>Falha final do provedor, já depois das novas tentativas.</summary>
public class LlmException : Exception
{
    public LlmException(string errorCode, string message, Exception? innerException = null)
        : base(message, innerException)
    {
        ErrorCode = errorCode;
    }

    /// <summary>Código técnico gravado na mensagem (ex.: <c>provider_unavailable</c>).</summary>
    public string ErrorCode { get; }
}

/// <summary>Códigos de erro do provedor gravados em <c>AssistantMessage.ErrorCode</c>.</summary>
public static class LlmErrorCodes
{
    public const string RateLimited = "provider_rate_limited";
    public const string Unavailable = "provider_unavailable";
    public const string Rejected = "provider_rejected";
    public const string InvalidResponse = "provider_invalid_response";
}
