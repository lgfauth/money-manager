namespace MoneyManager.Application.DTOs.Response;

/// <summary>Conversa na lista do assistente.</summary>
public class AssistantConversationResponseDto
{
    public string Id { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public int MessageCount { get; set; }
    public DateTime LastMessageAt { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>Histórico de uma conversa: a conversa e as mensagens em ordem cronológica.</summary>
public class AssistantConversationHistoryResponseDto
{
    public AssistantConversationResponseDto Conversation { get; set; } = new();
    public List<AssistantConversationMessageResponseDto> Messages { get; set; } = [];
}

/// <summary>
/// Mensagem do histórico. As respostas trazem as tabelas gravadas (<see cref="DisplayBlocks"/>) e os
/// cartões de confirmação (<see cref="PendingActions"/>), para a interface montar a conversa como na
/// primeira exibição, e a avaliação do usuário.
/// </summary>
public class AssistantConversationMessageResponseDto
{
    public string Id { get; set; } = string.Empty;

    /// <summary><c>User</c> ou <c>Assistant</c>.</summary>
    public string Role { get; set; } = string.Empty;

    public string Content { get; set; } = string.Empty;

    /// <summary><c>Processing</c>, <c>Ok</c>, <c>Error</c>, <c>Timeout</c> ou <c>Refused</c>.</summary>
    public string Status { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; }

    public List<AssistantDisplayBlockDto> DisplayBlocks { get; set; } = [];

    /// <summary>Cartões de confirmação das alterações propostas na resposta, com a situação atual.</summary>
    public List<AssistantPendingActionResponseDto> PendingActions { get; set; } = [];

    public AssistantFeedbackResponseDto? Feedback { get; set; }
}

/// <summary>Avaliação de uma resposta do assistente.</summary>
public class AssistantFeedbackResponseDto
{
    public string MessageId { get; set; } = string.Empty;

    /// <summary><c>up</c> ou <c>down</c>.</summary>
    public string Rating { get; set; } = string.Empty;

    public string? Reason { get; set; }
    public string? Comment { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}
