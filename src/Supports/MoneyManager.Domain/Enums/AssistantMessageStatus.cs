using System.Text.Json.Serialization;

namespace MoneyManager.Domain.Enums;

/// <summary>Situação de uma mensagem do assistente (e da pergunta que a originou).</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AssistantMessageStatus
{
    /// <summary>Pergunta em andamento: o assistente ainda está respondendo.</summary>
    Processing,

    /// <summary>Resposta concluída.</summary>
    Ok,

    /// <summary>Falha do provedor de IA ou do processamento.</summary>
    Error,

    /// <summary>Limite de tempo ou de iterações atingido.</summary>
    Timeout,

    /// <summary>Pergunta fora do domínio financeiro do app, recusada pelo assistente.</summary>
    Refused
}
