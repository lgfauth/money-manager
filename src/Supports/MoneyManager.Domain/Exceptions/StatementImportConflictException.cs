namespace MoneyManager.Domain.Exceptions;

/// <summary>
/// Operação de importação de extrato recusada pelo estado atual (conta sincronizada pelo Open Finance, job ativo
/// na conta ou importação em estado que não permite a ação). Responde 409.
/// </summary>
public class StatementImportConflictException : Exception
{
    public StatementImportConflictException(string message)
        : base(message) { }
}
