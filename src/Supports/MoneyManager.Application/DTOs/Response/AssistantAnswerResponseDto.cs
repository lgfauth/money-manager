namespace MoneyManager.Application.DTOs.Response;

/// <summary>
/// Tabela exibida abaixo de uma resposta do assistente, enviada no evento <c>tool_end</c> do
/// streaming (a resposta em JSON único deixou de existir na especificação 009, tarefa 7).
/// </summary>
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
