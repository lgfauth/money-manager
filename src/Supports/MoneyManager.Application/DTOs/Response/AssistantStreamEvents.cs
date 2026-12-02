using System.Text.Json.Serialization;

namespace MoneyManager.Application.DTOs.Response;

/// <summary>
/// Evento do streaming (SSE) de uma resposta do assistente. <see cref="EventName"/> é o nome do
/// evento SSE; o restante vai serializado no <c>data</c>. A ordem é: pares <c>tool_start</c> /
/// <c>tool_end</c> (com um <c>pending_action</c> logo depois do <c>tool_end</c> de uma ferramenta que
/// propôs uma alteração) e trechos <c>text_delta</c>, terminando sempre com um único <c>done</c> ou
/// <c>error</c>.
/// </summary>
public abstract record AssistantStreamEvent
{
    [JsonIgnore]
    public abstract string EventName { get; }
}

/// <summary>Uma ferramenta começou a executar.</summary>
/// <param name="Label">Texto amigável para a interface (ex.: "Consultando suas transações de outubro...").</param>
public sealed record AssistantToolStartEvent(string ToolUseId, string ToolName, string Label) : AssistantStreamEvent
{
    public const string Name = "tool_start";
    [JsonIgnore]
    public override string EventName => Name;
}

/// <summary>A ferramenta terminou; traz a tabela e a fonte quando houver.</summary>
public sealed record AssistantToolEndEvent(string ToolUseId, string ToolName, bool IsSuccess, AssistantDisplayBlockDto? Display)
    : AssistantStreamEvent
{
    public const string Name = "tool_end";
    [JsonIgnore]
    public override string EventName => Name;
}

/// <summary>
/// Uma ferramenta propôs uma alteração (ex.: trocar a categoria de uma transação). Nada foi gravado:
/// a interface mostra o cartão de confirmação com o antes e o depois.
/// </summary>
public sealed record AssistantPendingActionEvent(string ToolUseId, AssistantPendingActionResponseDto Action) : AssistantStreamEvent
{
    public const string Name = "pending_action";
    [JsonIgnore]
    public override string EventName => Name;
}

/// <summary>Trecho do texto da resposta. O texto gravado é a concatenação de todos os trechos.</summary>
public sealed record AssistantTextDeltaEvent(string Text) : AssistantStreamEvent
{
    public const string Name = "text_delta";
    [JsonIgnore]
    public override string EventName => Name;
}

/// <summary>Resposta concluída e gravada.</summary>
/// <param name="Status"><c>Ok</c> ou <c>Refused</c> (recusa fora do domínio).</param>
/// <param name="RemainingQuota">Perguntas que ainda restam hoje.</param>
/// <param name="CostUsd">Custo da resposta em dólares; nulo se o modelo não tiver preço.</param>
public sealed record AssistantDoneEvent(
    string ConversationId,
    string MessageId,
    string Status,
    int RemainingQuota,
    decimal? CostUsd) : AssistantStreamEvent
{
    public const string Name = "done";
    [JsonIgnore]
    public override string EventName => Name;
}

/// <summary>
/// Falha depois de o stream abrir (erro ou tempo esgotado). O texto já recebido deve ser
/// descartado: a mensagem gravada é <see cref="Message"/>. Os IDs ficam nulos quando a falha
/// aconteceu antes de a resposta ser gravada.
/// </summary>
/// <param name="Status"><c>Error</c> ou <c>Timeout</c>.</param>
public sealed record AssistantErrorEvent(
    string? ConversationId,
    string? MessageId,
    string Status,
    string ErrorCode,
    string Message) : AssistantStreamEvent
{
    public const string Name = "error";
    [JsonIgnore]
    public override string EventName => Name;
}
