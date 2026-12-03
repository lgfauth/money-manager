namespace MoneyManager.Application.DTOs.Request;

/// <summary>
/// Corpo opcional de <c>POST /api/assistant/actions/{id}/confirm</c>. Num lote
/// (<c>RecategorizeBatch</c>), escolhe as transações a alterar; sem corpo ou sem a lista, todas.
/// Na proposta individual é ignorado.
/// </summary>
public class ConfirmAssistantActionRequestDto
{
    /// <summary>Ids das transações do lote a alterar (<c>Items[].TransactionId</c> do cartão).</summary>
    public List<string>? TransactionIds { get; set; }
}
