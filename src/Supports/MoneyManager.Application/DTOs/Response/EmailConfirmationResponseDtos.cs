namespace MoneyManager.Application.DTOs.Response;

/// <summary>Resultado da confirmação pelo link.</summary>
public enum ConfirmEmailStatus
{
    /// <summary>E-mail confirmado agora.</summary>
    Confirmed,

    /// <summary>O e-mail já estava confirmado; nada mudou.</summary>
    AlreadyConfirmed,
}

public class ConfirmEmailResponseDto
{
    public ConfirmEmailStatus Status { get; set; }
}

/// <summary>Resultado do pedido de reenvio da confirmação.</summary>
public enum ResendEmailConfirmationStatus
{
    /// <summary>Novo e-mail de confirmação enfileirado; os links anteriores deixaram de valer.</summary>
    Sent,

    /// <summary>O e-mail já está confirmado; nada foi enviado.</summary>
    AlreadyConfirmed,
}

public class ResendEmailConfirmationResponseDto
{
    public ResendEmailConfirmationStatus Status { get; set; }
}
