namespace MoneyManager.Application.DTOs.Request;

/// <summary>Ativa (<c>true</c>) ou desativa (<c>false</c>) os lembretes de ausência por e-mail.</summary>
public class UpdateInactivityRemindersRequestDto
{
    public bool? Enabled { get; set; }
}
