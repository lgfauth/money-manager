using System.Text.Json.Serialization;

namespace MoneyManager.Domain.Enums;

/// <summary>Situação de uma alteração proposta pelo assistente, que só é gravada com a confirmação do usuário.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AssistantPendingActionStatus
{
    /// <summary>Aguardando o usuário confirmar ou cancelar.</summary>
    Pending,

    /// <summary>Confirmada pelo usuário: a alteração foi gravada.</summary>
    Confirmed,

    /// <summary>Cancelada pelo usuário: nada foi gravado.</summary>
    Cancelled,

    /// <summary>
    /// Prazo de confirmação vencido sem resposta. Não é gravado: é calculado a partir de
    /// <c>ExpiresAt</c>, e o índice TTL apaga a proposta pendente vencida.
    /// </summary>
    Expired
}
