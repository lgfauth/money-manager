namespace MoneyManager.Domain.Exceptions;

/// <summary>
/// Importação de extrato recusada por dados inválidos (conta de tipo não aceito, itens a corrigir); nada é
/// gravado. <see cref="Errors"/> traz um texto por problema. Responde 400 (é uma <see cref="InvalidOperationException"/>).
/// </summary>
public class StatementImportValidationException : InvalidOperationException
{
    public IReadOnlyList<string> Errors { get; }

    public StatementImportValidationException(string message, IReadOnlyList<string>? errors = null)
        : base(message)
    {
        Errors = errors ?? [];
    }
}
