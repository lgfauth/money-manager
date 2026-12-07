using System.Text.Json.Serialization;

namespace MoneyManager.Domain.Enums;

/// <summary>
/// Situação de um item da fila de e-mails.
/// Fluxo: Pending → Sending → Sent | Failed; Sending → Pending (nova tentativa ou item preso).
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum EmailOutboxStatus
{
    Pending,
    Sending,
    Sent,
    Failed
}
