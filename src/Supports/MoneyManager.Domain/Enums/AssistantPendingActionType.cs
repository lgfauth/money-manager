using System.Text.Json.Serialization;

namespace MoneyManager.Domain.Enums;

/// <summary>Tipo de alteração que o assistente pode propor.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AssistantPendingActionType
{
    /// <summary>Trocar a categoria de uma transação de conta ou de uma compra de cartão.</summary>
    Recategorize
}
