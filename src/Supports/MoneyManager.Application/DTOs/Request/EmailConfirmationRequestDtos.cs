namespace MoneyManager.Application.DTOs.Request;

/// <summary>Confirmação de e-mail pelo token do link (sem sessão).</summary>
public class ConfirmEmailRequestDto
{
    public string Token { get; set; } = string.Empty;
}
