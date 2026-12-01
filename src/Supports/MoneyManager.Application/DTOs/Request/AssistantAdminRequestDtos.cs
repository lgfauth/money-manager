namespace MoneyManager.Application.DTOs.Request;

/// <summary>Configurações do assistente editadas pelo operador no Backoffice.</summary>
public class AssistantSettingsUpdateRequestDto
{
    public bool Enabled { get; set; }

    /// <summary>Modelo; precisa estar na tabela de preços (<c>Assistant:Pricing</c>).</summary>
    public string Model { get; set; } = string.Empty;

    /// <summary>Perguntas por usuário por dia, de 1 a 50.</summary>
    public int DailyQuota { get; set; }

    /// <summary>Teto de custo do mês em dólares, maior que zero.</summary>
    public decimal MonthlyCostCapUsd { get; set; }

    /// <summary>Taxa de erro do dia, em porcentagem (1 a 100), que dispara o alerta no Dashboard.</summary>
    public int ErrorAlertThresholdPercent { get; set; }
}

/// <summary>Nova versão do system prompt; é criada desativada.</summary>
public class AssistantPromptCreateRequestDto
{
    public string Content { get; set; } = string.Empty;

    /// <summary>Anotação do operador sobre o que mudou nesta versão.</summary>
    public string? Notes { get; set; }
}
