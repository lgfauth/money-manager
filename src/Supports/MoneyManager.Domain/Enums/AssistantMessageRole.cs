using System.Text.Json.Serialization;

namespace MoneyManager.Domain.Enums;

/// <summary>Autor de uma mensagem da conversa com o assistente.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AssistantMessageRole
{
    User,
    Assistant
}
