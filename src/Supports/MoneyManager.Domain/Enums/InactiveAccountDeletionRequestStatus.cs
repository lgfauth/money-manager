using System.Text.Json.Serialization;

namespace MoneyManager.Domain.Enums;

/// <summary>
/// Situação de um pedido de exclusão de conta inativa (especificação 015).
/// Fluxo: Pending → Processing → Completed | Cancelled | Failed; Processing → Pending (pedido preso).
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum InactiveAccountDeletionRequestStatus
{
    /// <summary>Aguardando o Worker.</summary>
    Pending,

    /// <summary>Reservado pelo Worker, em execução.</summary>
    Processing,

    /// <summary>Conta excluída; o pedido guarda as contagens.</summary>
    Completed,

    /// <summary>A conta deixou de ser elegível antes da execução; nada foi apagado.</summary>
    Cancelled,

    /// <summary>Erro na execução; o usuário não foi apagado e um novo pedido pode ser feito.</summary>
    Failed
}
