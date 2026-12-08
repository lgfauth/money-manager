namespace MoneyManager.Domain.Exceptions;

/// <summary>
/// Pedido de exclusão de conta inativa recusado (especificação 015): a conta não cumpre a regra de
/// elegibilidade ou o e-mail digitado não confere. Respondida com 400 pela API Backoffice, com o
/// código e a mensagem. A mensagem nunca traz o e-mail do usuário nem o digitado.
/// </summary>
public class InactiveAccountDeletionRejectedException : Exception
{
    /// <summary>Código do e-mail digitado diferente do e-mail do usuário.</summary>
    public const string EmailMismatchCode = "EmailMismatch";

    public InactiveAccountDeletionRejectedException(string code, string message, DateTime? deletionEligibleAt = null)
        : base(message)
    {
        Code = code;
        DeletionEligibleAt = deletionEligibleAt;
    }

    /// <summary>Código da regra de elegibilidade (ex.: <c>PremiumActive</c>) ou <see cref="EmailMismatchCode"/>.</summary>
    public string Code { get; }

    /// <summary>Quando o prazo ainda não terminou, a data a partir da qual a conta pode ser excluída.</summary>
    public DateTime? DeletionEligibleAt { get; }
}
