using MoneyManager.Application.Services;
using MoneyManager.Domain.Exceptions;

namespace MoneyManager.Infrastructure.Services.Statements;

/// <summary>
/// Leitor nativo da fatura de cartão em OFX (bloco <c>CCSTMTRS</c>), sem IA. Usa o <see cref="OfxParser"/>, com as
/// mesmas proteções do leitor de extrato (codificação, DTD, 5 MB e 5.000 lançamentos); recusa extrato de conta,
/// mais de um cartão e arquivo sem lançamentos.
/// </summary>
public class OfxCreditCardStatementReader : IOfxCreditCardStatementReader
{
    public const string InvalidFileMessage =
        "O arquivo enviado não é uma fatura OFX válida. Exporte a fatura do cartão novamente em OFX.";
    public const string BankStatementMessage =
        "Este arquivo é um extrato de conta. Para contas, use a importação de extrato.";
    public const string MultipleCardsMessage =
        "O arquivo tem faturas de mais de um cartão. Exporte a fatura de um cartão por vez.";
    public const string NoStatementMessage =
        "O arquivo OFX não tem fatura de cartão de crédito. Exporte a fatura do cartão em OFX.";
    public const string NoTransactionsMessage =
        "A fatura OFX não tem lançamentos. Confira se exportou a fatura certa.";
    public const string TooManyTransactionsMessage =
        "A fatura tem mais de 5.000 lançamentos. Exporte a fatura de um mês por vez.";
    public const string TooLargeMessage =
        "O arquivo OFX é grande demais (máximo de 5 MB). Exporte a fatura de um mês por vez.";
    public const string DtdMessage =
        "O arquivo OFX tem declarações não permitidas (DTD ou entidades). Exporte a fatura novamente pelo banco.";

    public OfxCreditCardStatement Read(byte[] content)
    {
        var root = OfxParser.Parse(content, failure => new InvalidInvoiceFileException(failure switch
        {
            OfxParseFailure.TooLarge => TooLargeMessage,
            OfxParseFailure.Dtd => DtdMessage,
            _ => InvalidFileMessage
        }));

        return Extract(root);
    }

    private static OfxCreditCardStatement Extract(OfxNode root)
    {
        if (OfxParser.Descendants(root, "BANKMSGSRSV1").Any() || OfxParser.Descendants(root, "STMTRS").Any())
            throw new InvalidInvoiceFileException(BankStatementMessage);

        var statements = OfxParser.Descendants(root, "CCSTMTRS").ToList();
        if (statements.Count == 0)
            throw new InvalidInvoiceFileException(NoStatementMessage);
        if (statements.Count > 1)
            throw new InvalidInvoiceFileException(MultipleCardsMessage);

        var statement = statements[0];
        var transactionList = OfxParser.Descendants(statement, "BANKTRANLIST").FirstOrDefault();
        var institution = OfxParser.Descendants(root, "FI").FirstOrDefault();

        var transactionNodes = transactionList is null ? [] : OfxParser.Descendants(transactionList, "STMTTRN").ToList();
        if (transactionNodes.Count == 0)
            throw new InvalidInvoiceFileException(NoTransactionsMessage);
        if (transactionNodes.Count > OfxParser.MaxTransactions)
            throw new InvalidInvoiceFileException(TooManyTransactionsMessage);

        return new OfxCreditCardStatement(
            IssuerName: OfxParser.NullIfEmpty(OfxParser.FindValue(institution, "ORG"))
                        ?? OfxParser.NullIfEmpty(OfxParser.FindValue(institution, "FID")),
            PeriodStart: OfxParser.ParseDate(OfxParser.FindValue(transactionList, "DTSTART")),
            PeriodEnd: OfxParser.ParseDate(OfxParser.FindValue(transactionList, "DTEND")),
            Transactions: transactionNodes.Select(OfxParser.ReadTransaction).ToList());
    }
}
