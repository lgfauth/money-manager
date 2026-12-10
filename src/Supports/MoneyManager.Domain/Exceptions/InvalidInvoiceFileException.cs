namespace MoneyManager.Domain.Exceptions;

/// <summary>
/// Arquivo de fatura de cartão recusado pelas regras de formato ou segurança (OFX ilegível, extrato de conta,
/// mais de um cartão, sem lançamentos, com DTD, acima dos limites). Responde 400 (é uma
/// <see cref="InvalidOperationException"/>).
/// </summary>
public class InvalidInvoiceFileException : InvalidOperationException
{
    public InvalidInvoiceFileException(string message)
        : base(message) { }
}
