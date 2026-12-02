using System.Text.Json.Serialization;

namespace MoneyManager.Domain.Enums;

/// <summary>Origem do lançamento alterado por uma proposta do assistente.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AssistantTransactionSource
{
    /// <summary>Transação de conta bancária (<c>transactions</c>).</summary>
    Account,

    /// <summary>Compra de cartão de crédito (<c>credit_card_transactions</c>).</summary>
    Card
}
