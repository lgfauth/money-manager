namespace MoneyManager.Application.DTOs.Response;

/// <summary>
/// Resposta do pedido de recuperação: sempre a mesma, exista a conta ou não, para não revelar quais
/// e-mails estão cadastrados.
/// </summary>
public class ForgotPasswordResponseDto
{
    public string Message { get; set; } = string.Empty;
}
