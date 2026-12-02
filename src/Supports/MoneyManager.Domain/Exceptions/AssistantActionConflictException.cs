namespace MoneyManager.Domain.Exceptions;

/// <summary>
/// A alteração proposta pelo assistente não pode mais ser confirmada ou cancelada (expirou, foi
/// cancelada, já foi aplicada ou a transação mudou depois da proposta). Nada é gravado. Respondida
/// com 409 pelo <c>ExceptionHandlingMiddleware</c>, com a mensagem para o usuário.
/// </summary>
public class AssistantActionConflictException : Exception
{
    public AssistantActionConflictException(string message)
        : base(message) { }
}
