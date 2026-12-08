namespace MoneyManager.Application.DTOs.Response;

/// <summary>Preferência de lembretes de ausência por e-mail.</summary>
public class InactivityRemindersResponseDto
{
    /// <summary>Se a pessoa recebe o lembrete de ausência (o aviso final é enviado sempre).</summary>
    public bool Enabled { get; set; }

    /// <summary>Desde quando os lembretes estão desativados; vazio quando ativos.</summary>
    public DateTime? DisabledAt { get; set; }
}
