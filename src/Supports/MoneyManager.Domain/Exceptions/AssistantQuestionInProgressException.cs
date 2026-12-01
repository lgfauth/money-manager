namespace MoneyManager.Domain.Exceptions;

/// <summary>
/// O usuário já tem uma pergunta ao assistente em andamento. Respondida com 409 pelo
/// <c>ExceptionHandlingMiddleware</c>; impede que perguntas simultâneas ultrapassem a cota.
/// </summary>
public class AssistantQuestionInProgressException : Exception
{
    public const string DefaultMessage = "Aguarde a resposta da pergunta anterior antes de enviar outra.";

    public AssistantQuestionInProgressException(string message = DefaultMessage)
        : base(message) { }
}
