namespace MoneyManager.Application.DTOs.Response;

/// <summary>
/// Alteração proposta pelo assistente, exibida como cartão de confirmação: o antes e o depois e a
/// situação atual. Vem no evento <c>pending_action</c>, no histórico da conversa e nas respostas de
/// confirmar e cancelar.
/// </summary>
public class AssistantPendingActionResponseDto
{
    public string Id { get; set; } = string.Empty;

    /// <summary>Resposta do assistente que fez a proposta.</summary>
    public string MessageId { get; set; } = string.Empty;

    /// <summary><c>Recategorize</c> (uma transação) ou <c>RecategorizeBatch</c> (lote, em <see cref="Items"/>).</summary>
    public string Type { get; set; } = string.Empty;

    /// <summary><c>Pending</c>, <c>Confirmed</c>, <c>Cancelled</c> ou <c>Expired</c>.</summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>
    /// <c>Account</c> (transação de conta) ou <c>Card</c> (compra de cartão). No lote, este campo e os
    /// dados da transação abaixo ficam vazios: cada transação está em <see cref="Items"/>.
    /// </summary>
    public string Source { get; set; } = string.Empty;

    public string Description { get; set; } = string.Empty;

    /// <summary>Data da transação ou da compra.</summary>
    public DateTime Date { get; set; }

    /// <summary>Valor da transação ou valor total da compra.</summary>
    public decimal Amount { get; set; }

    public string Currency { get; set; } = "BRL";

    /// <summary>Parcelas da compra; 1 para transação de conta ou compra à vista.</summary>
    public int Installments { get; set; } = 1;

    public string FromCategoryName { get; set; } = string.Empty;
    public string ToCategoryName { get; set; } = string.Empty;

    /// <summary>Prazo para confirmar.</summary>
    public DateTime ExpiresAt { get; set; }

    /// <summary>Quando foi confirmada ou cancelada.</summary>
    public DateTime? ResolvedAt { get; set; }

    /// <summary>Transações do lote, com a situação de cada uma; vazia na proposta individual.</summary>
    public List<AssistantPendingActionItemResponseDto> Items { get; set; } = [];
}

/// <summary>Uma transação de uma recategorização em lote.</summary>
public class AssistantPendingActionItemResponseDto
{
    /// <summary>Transação de conta ou compra de cartão; identifica o item na confirmação seletiva.</summary>
    public string TransactionId { get; set; } = string.Empty;

    /// <summary><c>Account</c> ou <c>Card</c>.</summary>
    public string Source { get; set; } = string.Empty;

    public string Description { get; set; } = string.Empty;
    public DateTime Date { get; set; }
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "BRL";
    public int Installments { get; set; } = 1;
    public string FromCategoryName { get; set; } = string.Empty;
    public string ToCategoryName { get; set; } = string.Empty;

    /// <summary><c>Pending</c>, <c>Applied</c>, <c>Failed</c> ou <c>NotSelected</c>.</summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>Motivo de não ter sido alterada, quando <see cref="Status"/> é <c>Failed</c>.</summary>
    public string? FailureMessage { get; set; }
}
