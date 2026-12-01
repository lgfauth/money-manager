namespace MoneyManager.Application.DTOs.Response;

/// <summary>Resposta do assistente a uma pergunta.</summary>
public class AssistantAnswerResponseDto
{
    public string ConversationId { get; set; } = string.Empty;

    /// <summary>Id da mensagem de resposta (usado depois na avaliação 👍/👎).</summary>
    public string MessageId { get; set; } = string.Empty;

    /// <summary><c>Ok</c>, <c>Refused</c>, <c>Error</c> ou <c>Timeout</c>.</summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>Texto da resposta, ou mensagem amigável quando houve erro ou timeout.</summary>
    public string Content { get; set; } = string.Empty;

    /// <summary>Tabelas montadas a partir das ferramentas, não do texto do modelo.</summary>
    public List<AssistantDisplayBlockDto> DisplayBlocks { get; set; } = [];
}

public class AssistantDisplayBlockDto
{
    public string ToolName { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public List<AssistantDisplayColumnDto> Columns { get; set; } = [];
    public List<Dictionary<string, string?>> Rows { get; set; } = [];
    public AssistantDisplaySourceDto? Source { get; set; }
}

public class AssistantDisplayColumnDto
{
    public string Key { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;

    /// <summary><c>text</c>, <c>money</c>, <c>date</c> ou <c>number</c>.</summary>
    public string Kind { get; set; } = "text";
}

/// <summary>Fonte da resposta e filtros aceitos pela página de transações.</summary>
public class AssistantDisplaySourceDto
{
    public int ItemCount { get; set; }
    public DateTime? StartDate { get; set; }
    public DateTime? EndDate { get; set; }
    public string? CategoryId { get; set; }
    public string? AccountId { get; set; }
    public string? TransactionType { get; set; }
    public string? Tab { get; set; }
    public bool HasTextFilter { get; set; }
}
