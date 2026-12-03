using System.Text.Json;
using MoneyManager.Domain.Entities;

namespace MoneyManager.Application.Services.Assistant;

/// <summary>
/// Ferramenta que o modelo pode chamar. O modelo escolhe a ferramenta e os argumentos; a
/// ferramenta consulta os dados do usuário do <see cref="ToolContext"/>, soma e devolve números
/// prontos. Nenhum schema aceita <c>userId</c>: o usuário vem sempre do JWT.
/// </summary>
public interface IAssistantTool
{
    /// <summary>Nome enviado ao modelo (ex.: <c>buscar_transacoes</c>).</summary>
    string Name { get; }

    /// <summary>Descrição em português que orienta o modelo sobre quando usar a ferramenta.</summary>
    string Description { get; }

    /// <summary>JSON Schema dos argumentos.</summary>
    JsonElement InputSchema { get; }

    /// <summary>Rótulo amigável exibido enquanto a ferramenta executa.</summary>
    string GetStatusLabel(JsonElement arguments);

    /// <summary>
    /// Executa a ferramenta. Argumento inválido não lança exceção: devolve um resultado com erro
    /// para o modelo corrigir a chamada.
    /// </summary>
    Task<AssistantToolResult> ExecuteAsync(ToolContext context, JsonElement arguments, CancellationToken cancellationToken);
}

/// <summary>Contexto de execução de uma ferramenta.</summary>
/// <param name="UserId">Usuário do JWT. Toda consulta filtra por ele.</param>
public sealed record ToolContext(string UserId)
{
    /// <summary>Conversa da pergunta em andamento; nula fora do loop do agente.</summary>
    public string? ConversationId { get; init; }

    /// <summary>
    /// Resposta que está sendo montada (já com o id que será gravado); nula fora do loop do agente.
    /// Ferramentas de escrita ligam a proposta a ela.
    /// </summary>
    public string? MessageId { get; init; }

    /// <summary>
    /// Teto de transações propostas na resposta em andamento, compartilhado pelas ferramentas de
    /// escrita da pergunta; nulo fora do loop do agente.
    /// </summary>
    public AssistantProposalBudget? ProposalBudget { get; init; }
}

/// <summary>
/// Resultado de uma ferramenta, em três partes separadas: o texto compacto para o modelo, a
/// tabela para a interface e a fonte (quantidade de lançamentos e filtros aplicados).
/// </summary>
public sealed record AssistantToolResult
{
    /// <summary>Texto (JSON compacto) devolvido ao modelo como <c>tool_result</c>.</summary>
    public required string ModelContent { get; init; }

    /// <summary>Resumo curto gravado na mensagem (contagem, total), sem o payload.</summary>
    public required string Summary { get; init; }

    public bool IsError { get; init; }

    /// <summary>Código técnico do erro, quando <see cref="IsError"/> é verdadeiro.</summary>
    public string? ErrorCode { get; init; }

    /// <summary>Tabela exibida abaixo da resposta, limitada a <see cref="AssistantToolLimits.MaxDisplayRows"/> linhas.</summary>
    public AssistantDisplayBlock? Display { get; init; }

    /// <summary>Fonte da resposta; também fica em <see cref="AssistantDisplayBlock.Source"/>.</summary>
    public AssistantDisplaySource? Source { get; init; }

    /// <summary>
    /// Alteração proposta por uma ferramenta de escrita, já gravada como pendente. Vira o cartão de
    /// confirmação (evento <c>pending_action</c>); nada é alterado até o usuário confirmar.
    /// </summary>
    public AssistantPendingAction? PendingAction { get; init; }

    public static AssistantToolResult Success(
        string modelContent,
        string summary,
        AssistantDisplayBlock? display = null,
        AssistantDisplaySource? source = null)
    {
        if (display is not null)
            display.Source = source;

        return new AssistantToolResult
        {
            ModelContent = modelContent,
            Summary = summary,
            Display = display,
            Source = source
        };
    }

    public static AssistantToolResult Error(string errorCode, string message)
        => new()
        {
            IsError = true,
            ErrorCode = errorCode,
            ModelContent = JsonSerializer.Serialize(new { erro = message }, AssistantToolJson.Options),
            Summary = $"erro: {errorCode}"
        };
}

/// <summary>Códigos de erro devolvidos pelas ferramentas.</summary>
public static class AssistantToolErrorCodes
{
    public const string InvalidArguments = "invalid_arguments";
    public const string UnknownTool = "unknown_tool";
    public const string NotFound = "not_found";
    public const string ToolFailed = "tool_failed";

    /// <summary>A alteração pedida não é permitida (categoria incompatível, transferência, limite atingido etc.).</summary>
    public const string NotAllowed = "not_allowed";
}

/// <summary>Limites comuns a todas as ferramentas.</summary>
public static class AssistantToolLimits
{
    /// <summary>Período máximo de uma chamada, em meses.</summary>
    public const int MaxPeriodMonths = 24;

    /// <summary>Quantidade máxima de itens devolvidos numa lista.</summary>
    public const int MaxItems = 50;

    /// <summary>Linhas máximas da tabela exibida na interface.</summary>
    public const int MaxDisplayRows = 10;

    /// <summary>Tamanho máximo da descrição de um lançamento enviada ao modelo.</summary>
    public const int MaxDescriptionLength = 80;
}
