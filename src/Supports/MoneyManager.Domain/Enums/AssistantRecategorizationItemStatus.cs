using System.Text.Json.Serialization;

namespace MoneyManager.Domain.Enums;

/// <summary>
/// Situação de uma transação dentro de uma recategorização em lote. A situação do lote em si
/// (pendente, confirmado, cancelado, expirado) fica em <see cref="AssistantPendingActionStatus"/>.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AssistantRecategorizationItemStatus
{
    /// <summary>Ainda não processada: lote pendente, cancelado, expirado ou confirmação interrompida.</summary>
    Pending,

    /// <summary>A nova categoria foi gravada.</summary>
    Applied,

    /// <summary>A confirmação conferiu o item e não gravou (mudou depois da proposta, fatura fechada etc.).</summary>
    Failed,

    /// <summary>O usuário confirmou o lote sem selecionar esta transação.</summary>
    NotSelected
}
