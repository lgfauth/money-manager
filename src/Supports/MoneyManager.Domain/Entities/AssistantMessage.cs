using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using MoneyManager.Domain.Enums;

namespace MoneyManager.Domain.Entities;

/// <summary>
/// Mensagem de uma conversa com o assistente: a pergunta do usuário ou a resposta do assistente.
/// A resposta guarda o uso do modelo (tokens, custo, latência), as chamadas de ferramenta com o
/// resultado resumido, os dados de exibição (tabelas) e a avaliação do usuário.
/// </summary>
[BsonIgnoreExtraElements]
public class AssistantMessage
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string Id { get; set; } = ObjectId.GenerateNewId().ToString();

    [BsonElement("conversationId")]
    public string ConversationId { get; set; } = string.Empty;

    [BsonElement("userId")]
    public string UserId { get; set; } = string.Empty;

    [BsonElement("role")]
    [BsonRepresentation(BsonType.String)]
    public AssistantMessageRole Role { get; set; }

    [BsonElement("content")]
    public string Content { get; set; } = string.Empty;

    /// <summary>
    /// Situação da mensagem. Na pergunta do usuário, começa em <see cref="AssistantMessageStatus.Processing"/>
    /// e recebe o resultado final da resposta; o índice único parcial sobre esse valor impede duas
    /// perguntas simultâneas do mesmo usuário.
    /// </summary>
    [BsonElement("status")]
    [BsonRepresentation(BsonType.String)]
    public AssistantMessageStatus Status { get; set; } = AssistantMessageStatus.Processing;

    /// <summary>Código técnico do erro, quando <see cref="Status"/> é erro ou timeout.</summary>
    [BsonElement("errorCode")]
    public string? ErrorCode { get; set; }

    [BsonElement("toolCalls")]
    public List<AssistantToolCall> ToolCalls { get; set; } = [];

    /// <summary>Tabelas montadas a partir do resultado das ferramentas, para reabrir o histórico.</summary>
    [BsonElement("displayBlocks")]
    public List<AssistantDisplayBlock> DisplayBlocks { get; set; } = [];

    /// <summary>
    /// Alterações propostas nesta resposta (cartões de confirmação), com a cópia do antes e depois.
    /// A situação de cada uma é lida de <see cref="AssistantPendingAction"/>.
    /// </summary>
    [BsonElement("actionProposals")]
    public List<AssistantActionProposal> ActionProposals { get; set; } = [];

    [BsonElement("model")]
    public string? Model { get; set; }

    [BsonElement("promptVersion")]
    public int? PromptVersion { get; set; }

    /// <summary>Tokens de entrada não cacheados (somados em todas as iterações do loop).</summary>
    [BsonElement("inputTokens")]
    public long InputTokens { get; set; }

    [BsonElement("outputTokens")]
    public long OutputTokens { get; set; }

    [BsonElement("cacheCreationInputTokens")]
    public long CacheCreationInputTokens { get; set; }

    [BsonElement("cacheReadInputTokens")]
    public long CacheReadInputTokens { get; set; }

    /// <summary>
    /// Custo em dólares, nulo quando o modelo não tem preço configurado. Gravado como Decimal128
    /// para permitir somas no MongoDB (teto mensal e Dashboard).
    /// </summary>
    [BsonElement("costUsd")]
    [BsonRepresentation(BsonType.Decimal128)]
    public decimal? CostUsd { get; set; }

    [BsonElement("latencyMs")]
    public long LatencyMs { get; set; }

    [BsonElement("iterations")]
    public int Iterations { get; set; }

    [BsonElement("feedback")]
    public AssistantFeedback? Feedback { get; set; }

    [BsonElement("isDeleted")]
    public bool IsDeleted { get; set; }

    [BsonElement("createdAt")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [BsonElement("updatedAt")]
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// Chamada de ferramenta feita pelo assistente. Guarda só o resumo do resultado (contagem, total),
/// nunca o payload inteiro, para não duplicar dado financeiro.
/// </summary>
public class AssistantToolCall
{
    [BsonElement("name")]
    public string Name { get; set; } = string.Empty;

    /// <summary>Argumentos enviados pelo modelo, em JSON.</summary>
    [BsonElement("argumentsJson")]
    public string ArgumentsJson { get; set; } = "{}";

    [BsonElement("resultSummary")]
    public string ResultSummary { get; set; } = string.Empty;

    [BsonElement("isSuccess")]
    public bool IsSuccess { get; set; }

    [BsonElement("errorCode")]
    public string? ErrorCode { get; set; }

    [BsonElement("durationMs")]
    public long DurationMs { get; set; }
}

/// <summary>
/// Tabela exibida abaixo da resposta, montada a partir do resultado de uma ferramenta e não do
/// texto do modelo. Valores monetários ficam em texto invariante (ex.: <c>1234.56</c>) para a
/// interface formatar e aplicar o modo de ocultar valores.
/// </summary>
public class AssistantDisplayBlock
{
    /// <summary>Nome da ferramenta que gerou a tabela.</summary>
    [BsonElement("toolName")]
    public string ToolName { get; set; } = string.Empty;

    [BsonElement("title")]
    public string Title { get; set; } = string.Empty;

    [BsonElement("columns")]
    public List<AssistantDisplayColumn> Columns { get; set; } = [];

    /// <summary>Linhas da tabela; cada linha mapeia a chave da coluna para o valor.</summary>
    [BsonElement("rows")]
    public List<Dictionary<string, string?>> Rows { get; set; } = [];

    [BsonElement("source")]
    public AssistantDisplaySource? Source { get; set; }
}

/// <summary>Coluna de uma tabela exibida pelo assistente.</summary>
public class AssistantDisplayColumn
{
    [BsonElement("key")]
    public string Key { get; set; } = string.Empty;

    [BsonElement("label")]
    public string Label { get; set; } = string.Empty;

    /// <summary>Tipo do valor: <c>text</c>, <c>money</c>, <c>date</c> ou <c>number</c>.</summary>
    [BsonElement("kind")]
    public string Kind { get; set; } = "text";
}

/// <summary>
/// Fonte de uma resposta ("baseado em N transações de outubro") e os filtros que a página de
/// transações aceita pela URL, para montar o link.
/// </summary>
public class AssistantDisplaySource
{
    [BsonElement("itemCount")]
    public int ItemCount { get; set; }

    [BsonElement("startDate")]
    public DateTime? StartDate { get; set; }

    [BsonElement("endDate")]
    public DateTime? EndDate { get; set; }

    [BsonElement("categoryId")]
    public string? CategoryId { get; set; }

    [BsonElement("accountId")]
    public string? AccountId { get; set; }

    /// <summary>Tipo de transação de conta, como aceito pelo filtro <c>type</c> da página.</summary>
    [BsonElement("transactionType")]
    public string? TransactionType { get; set; }

    /// <summary>Aba da página de transações: <c>bank</c> ou <c>card</c>.</summary>
    [BsonElement("tab")]
    public string? Tab { get; set; }

    /// <summary>Verdadeiro quando o filtro principal foi texto livre (a página não aceita pela URL).</summary>
    [BsonElement("hasTextFilter")]
    public bool HasTextFilter { get; set; }
}

/// <summary>
/// Cartão de confirmação mostrado numa resposta: aponta para a <see cref="AssistantPendingAction"/>
/// e guarda a cópia do antes e depois, que continua visível depois que a proposta pendente vence e
/// é apagada pelo índice TTL.
/// </summary>
public class AssistantActionProposal
{
    [BsonElement("actionId")]
    public string ActionId { get; set; } = string.Empty;

    [BsonElement("type")]
    [BsonRepresentation(BsonType.String)]
    public AssistantPendingActionType Type { get; set; } = AssistantPendingActionType.Recategorize;

    [BsonElement("payload")]
    public AssistantRecategorizationPayload Payload { get; set; } = new();

    /// <summary>Itens do lote no momento da proposta; vazia na proposta individual.</summary>
    [BsonElement("items")]
    public List<AssistantRecategorizationItem> Items { get; set; } = [];

    [BsonElement("expiresAt")]
    public DateTime ExpiresAt { get; set; }
}

/// <summary>Avaliação do usuário para uma resposta. Pode ser alterada depois.</summary>
public class AssistantFeedback
{
    [BsonElement("rating")]
    [BsonRepresentation(BsonType.String)]
    public AssistantFeedbackRating Rating { get; set; }

    /// <summary>Motivo rápido do 👎: <c>wrong</c>, <c>misunderstood</c>, <c>slow</c> ou <c>other</c>.</summary>
    [BsonElement("reason")]
    public string? Reason { get; set; }

    [BsonElement("comment")]
    public string? Comment { get; set; }

    [BsonElement("createdAt")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [BsonElement("updatedAt")]
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
