using System.Text.Json.Serialization;

namespace MoneyManager.Domain.Enums;

/// <summary>
/// Estados do job de importação de extrato de conta bancária.
/// Fluxo: Queued → Processing → AwaitingReview | Failed (OFX nasce direto em AwaitingReview);
/// AwaitingReview → Confirming → Confirmed (ou volta a AwaitingReview se o cadastro falhar);
/// AwaitingReview | Failed → Discarded.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum StatementImportStatus
{
    Queued,
    Processing,
    AwaitingReview,
    Failed,
    Confirming,
    Confirmed,
    Discarded
}
