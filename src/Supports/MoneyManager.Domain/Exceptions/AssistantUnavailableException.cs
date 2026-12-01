namespace MoneyManager.Domain.Exceptions;

/// <summary>
/// Assistente indisponível: desligado pelo operador, sem prompt ativo ou sem chave do provedor.
/// Respondida com 503 pelo <c>ExceptionHandlingMiddleware</c>.
/// </summary>
public class AssistantUnavailableException : Exception
{
    public const string DefaultMessage = "O assistente está indisponível no momento. Tente novamente mais tarde.";

    public AssistantUnavailableException(string message = DefaultMessage)
        : base(message) { }
}
