namespace MoneyManager.Application.DTOs.Response;

/// <summary>Configurações atuais do assistente e os modelos que podem ser escolhidos.</summary>
public class AssistantSettingsResponseDto
{
    public bool Enabled { get; set; }
    public string Model { get; set; } = string.Empty;
    public int DailyQuota { get; set; }
    public decimal MonthlyCostCapUsd { get; set; }
    public int ErrorAlertThresholdPercent { get; set; }
    public string UpdatedBy { get; set; } = string.Empty;
    public DateTime UpdatedAt { get; set; }

    /// <summary>Modelos da tabela de preços, os únicos aceitos no campo <see cref="Model"/>.</summary>
    public List<string> AvailableModels { get; set; } = [];
}

/// <summary>Versão do system prompt.</summary>
public class AssistantPromptResponseDto
{
    public string Id { get; set; } = string.Empty;
    public int Version { get; set; }
    public string Content { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public string? Notes { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

/// <summary>
/// Resultado de uma alteração no Backoffice, com o valor anterior e o novo para o registro de
/// auditoria. <see cref="Previous"/> é nulo quando não havia valor antes.
/// </summary>
public sealed record AssistantAdminChange<T>(T? Previous, T Current);
