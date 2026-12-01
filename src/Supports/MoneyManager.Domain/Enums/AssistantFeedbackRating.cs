using System.Text.Json.Serialization;

namespace MoneyManager.Domain.Enums;

/// <summary>Avaliação do usuário para uma resposta do assistente.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AssistantFeedbackRating
{
    Up,
    Down
}
