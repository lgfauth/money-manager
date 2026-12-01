namespace MoneyManager.Application.DTOs.Response;

/// <summary>
/// Situação do usuário no assistente: cota do dia, disponibilidade e consentimento. O painel usa
/// para mostrar as perguntas restantes, a tela de aceite ou o aviso de indisponível.
/// </summary>
public class AssistantQuotaResponseDto
{
    /// <summary>Perguntas permitidas por dia (calendário de Brasília).</summary>
    public int DailyQuota { get; set; }

    /// <summary>Perguntas que já contam no dia (em andamento, respondidas ou recusadas).</summary>
    public int Used { get; set; }

    public int Remaining { get; set; }

    /// <summary>Instante (UTC) em que a cota renova: meia-noite do dia seguinte em Brasília.</summary>
    public DateTime ResetsAt { get; set; }

    /// <summary>Verdadeiro quando o assistente está ligado e o teto de custo do mês não foi atingido.</summary>
    public bool IsAvailable { get; set; }

    /// <summary>Motivo da indisponibilidade: <c>disabled</c> ou <c>cost_cap_reached</c>; nulo quando disponível.</summary>
    public string? UnavailableReason { get; set; }

    /// <summary>Verdadeiro quando o usuário aceitou a versão atual do consentimento.</summary>
    public bool ConsentAccepted { get; set; }

    /// <summary>Versão atual do texto de consentimento, a ser enviada no aceite.</summary>
    public string ConsentVersion { get; set; } = string.Empty;

    /// <summary>Data do aceite da versão atual; nula sem aceite válido.</summary>
    public DateTime? ConsentAcceptedAt { get; set; }
}
