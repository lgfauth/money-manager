namespace MoneyManager.Application.DTOs.Request;

/// <summary>Pedido do link de recuperação de senha ("Esqueci minha senha"), sem sessão.</summary>
public class ForgotPasswordRequestDto
{
    public string Email { get; set; } = string.Empty;
}

/// <summary>Nova senha definida pelo token do link de recuperação, sem sessão.</summary>
public class ResetPasswordRequestDto
{
    public string Token { get; set; } = string.Empty;

    public string NewPassword { get; set; } = string.Empty;
}
