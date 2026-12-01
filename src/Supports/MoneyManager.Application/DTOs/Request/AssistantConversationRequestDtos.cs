namespace MoneyManager.Application.DTOs.Request;

/// <summary>Página da lista de conversas do assistente (query string).</summary>
public class AssistantConversationListRequestDto
{
    public int Page { get; set; } = 1;

    /// <summary>De 1 a 50; padrão 20.</summary>
    public int PageSize { get; set; } = 20;
}

/// <summary>Novo título de uma conversa do assistente.</summary>
public class AssistantConversationRenameRequestDto
{
    public string Title { get; set; } = string.Empty;
}

/// <summary>Avaliação de uma resposta do assistente. Uma nova avaliação substitui a anterior.</summary>
public class AssistantFeedbackRequestDto
{
    /// <summary><c>up</c> ou <c>down</c>.</summary>
    public string Rating { get; set; } = string.Empty;

    /// <summary>
    /// Motivo do 👎: <c>wrong</c>, <c>misunderstood</c>, <c>slow</c> ou <c>other</c>. Ignorado no 👍.
    /// </summary>
    public string? Reason { get; set; }

    /// <summary>Comentário livre, até 500 caracteres.</summary>
    public string? Comment { get; set; }
}
