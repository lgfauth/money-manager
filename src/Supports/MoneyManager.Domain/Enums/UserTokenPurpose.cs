namespace MoneyManager.Domain.Enums;

/// <summary>Finalidade de um token de uso único enviado por e-mail (gravada como texto).</summary>
public enum UserTokenPurpose
{
    /// <summary>Confirmação do e-mail (cadastro, troca de e-mail e reenvio).</summary>
    EmailConfirmation,

    /// <summary>Recuperação de senha.</summary>
    PasswordReset,

    /// <summary>
    /// Desativação dos lembretes de ausência pelo link do e-mail (especificação 014): pode ser usado
    /// mais de uma vez enquanto válido e não invalida os anteriores ao ser emitido.
    /// </summary>
    InactivityReminderOptOut,
}
