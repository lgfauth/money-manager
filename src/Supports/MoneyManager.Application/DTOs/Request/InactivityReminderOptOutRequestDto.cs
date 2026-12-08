namespace MoneyManager.Application.DTOs.Request;

/// <summary>Desativação dos lembretes de ausência pelo token do link do e-mail, sem login.</summary>
public class InactivityReminderOptOutRequestDto
{
    public string Token { get; set; } = string.Empty;
}
