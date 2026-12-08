namespace MoneyManager.Application.DTOs.Request;

/// <summary>
/// Pedido de exclusão de uma conta inativa pelo admin (especificação 015). O e-mail digitado serve só
/// para a confirmação: não é gravado no pedido, na auditoria nem nos logs.
/// </summary>
public class InactiveAccountDeletionRequestDto
{
    /// <summary>E-mail do usuário digitado pelo admin para confirmar a exclusão.</summary>
    public string ConfirmEmail { get; set; } = string.Empty;

    /// <summary>Motivo da exclusão, com pelo menos 10 caracteres; não deve ter dados pessoais.</summary>
    public string Reason { get; set; } = string.Empty;
}
