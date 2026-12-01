namespace MoneyManager.Domain.Exceptions;

/// <summary>
/// O usuário ainda não aceitou a versão atual do consentimento do assistente. Respondida com
/// 428 (Precondition Required) pelo <c>ExceptionHandlingMiddleware</c>, para o painel distinguir
/// do 403 de premium e mostrar a tela de aceite.
/// </summary>
public class AssistantConsentRequiredException : Exception
{
    public const string DefaultMessage =
        "Para usar o assistente, leia e aceite o termo de uso dos seus dados pelo assistente.";

    public AssistantConsentRequiredException(string message = DefaultMessage)
        : base(message) { }
}
