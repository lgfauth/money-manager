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

    /// <summary><c>Recategorize</c>.</summary>
    public string Type { get; set; } = string.Empty;

    /// <summary><c>Pending</c>, <c>Confirmed</c>, <c>Cancelled</c> ou <c>Expired</c>.</summary>
    public string Status { get; set; } = string.Empty;

    /// <summary><c>Account</c> (transação de conta) ou <c>Card</c> (compra de cartão).</summary>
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
}
