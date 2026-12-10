namespace MoneyManager.Application.Services;

/// <summary>
/// Lê a fatura de cartão de crédito de um arquivo OFX (bloco <c>CCSTMTRS</c>, OFX 1.x em SGML ou 2.x em XML) sem
/// IA. Lança <see cref="MoneyManager.Domain.Exceptions.InvalidInvoiceFileException"/>, com mensagem em português,
/// quando o arquivo não pode ser usado (inválido, extrato de conta, mais de um cartão, sem lançamentos, com DTD
/// ou acima dos limites).
/// </summary>
public interface IOfxCreditCardStatementReader
{
    OfxCreditCardStatement Read(byte[] content);
}

/// <summary>
/// Fatura lida do OFX. <paramref name="IssuerName"/> vem de <c>FI/ORG</c> (ou <c>FI/FID</c>); o número da conta
/// do cartão (<c>ACCTID</c>) não é lido, pois não traz os dígitos do cartão. <paramref name="PeriodStart"/> e
/// <paramref name="PeriodEnd"/> são o <c>DTSTART</c>/<c>DTEND</c> da lista de lançamentos. As datas são o dia do
/// calendário à meia-noite UTC. Os lançamentos mantêm o sinal do arquivo (negativo = compra, positivo = crédito).
/// </summary>
public sealed record OfxCreditCardStatement(
    string? IssuerName,
    DateTime? PeriodStart,
    DateTime? PeriodEnd,
    IReadOnlyList<OfxStatementTransaction> Transactions);
