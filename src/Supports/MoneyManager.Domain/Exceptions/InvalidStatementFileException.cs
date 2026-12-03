namespace MoneyManager.Domain.Exceptions;

/// <summary>
/// Arquivo de extrato recusado pelas regras de formato ou segurança (OFX ilegível, de cartão de crédito,
/// com mais de uma conta, com DTD, acima dos limites). Responde 400 (é uma <see cref="InvalidOperationException"/>).
/// </summary>
public class InvalidStatementFileException : InvalidOperationException
{
    public InvalidStatementFileException(string message)
        : base(message) { }
}
