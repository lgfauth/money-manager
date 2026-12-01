namespace MoneyManager.Domain.Exceptions;

/// <summary>
/// O custo do assistente no mês (calendário de Brasília) atingiu o teto definido no Backoffice; ele
/// volta no mês seguinte. Respondida com 503 pelo <c>ExceptionHandlingMiddleware</c>.
/// </summary>
public class AssistantCostCapReachedException : Exception
{
    public const string DefaultMessage =
        "O assistente atingiu o limite de uso deste mês e volta no dia 1º do próximo mês.";

    public AssistantCostCapReachedException(string message = DefaultMessage)
        : base(message) { }
}
