using MoneyManager.Application.Services;
using MoneyManager.Domain.Exceptions;

namespace MoneyManager.Infrastructure.Services.Statements;

/// <summary>
/// Leitor nativo de OFX de conta, todo em memória e sem pacote externo. A leitura genérica do arquivo (codificação,
/// SGML/XML, recusa de DTD/entidades, limites, datas, valores e descrição) fica no <see cref="OfxParser"/>, comum
/// ao leitor de fatura de cartão; aqui ficam só o bloco de conta (<c>STMTRS</c>) e as mensagens do extrato.
/// </summary>
public class OfxStatementReader : IOfxStatementReader
{
    public const long MaxBytes = OfxParser.MaxBytes;
    public const int MaxTransactions = OfxParser.MaxTransactions;
    public const int MaxDescriptionLength = OfxParser.MaxDescriptionLength;

    public const string InvalidFileMessage =
        "O arquivo enviado não é um extrato OFX válido. Exporte o extrato da conta novamente em OFX.";
    public const string CreditCardStatementMessage =
        "Este arquivo é um extrato de cartão de crédito. Para cartões, use a importação de fatura.";
    public const string MultipleAccountsMessage =
        "O arquivo tem extratos de mais de uma conta. Exporte o extrato de uma conta por vez.";
    public const string NoStatementMessage =
        "O arquivo OFX não tem extrato de conta. Exporte o extrato da conta corrente, poupança ou investimento.";
    public const string TooManyTransactionsMessage =
        "O extrato tem mais de 5.000 lançamentos. Exporte um período menor.";
    public const string TooLargeMessage =
        "O arquivo OFX é grande demais (máximo de 5 MB). Exporte um período menor.";
    public const string DtdMessage =
        "O arquivo OFX tem declarações não permitidas (DTD ou entidades). Exporte o extrato novamente pelo banco.";

    public OfxStatement Read(byte[] content)
    {
        var root = OfxParser.Parse(content, failure => new InvalidStatementFileException(failure switch
        {
            OfxParseFailure.TooLarge => TooLargeMessage,
            OfxParseFailure.Dtd => DtdMessage,
            _ => InvalidFileMessage
        }));

        return Extract(root);
    }

    private static OfxStatement Extract(OfxNode root)
    {
        if (OfxParser.Descendants(root, "CREDITCARDMSGSRSV1").Any() || OfxParser.Descendants(root, "CCSTMTRS").Any())
            throw new InvalidStatementFileException(CreditCardStatementMessage);

        var statements = OfxParser.Descendants(root, "STMTRS").ToList();
        if (statements.Count == 0)
            throw new InvalidStatementFileException(NoStatementMessage);
        if (statements.Count > 1)
            throw new InvalidStatementFileException(MultipleAccountsMessage);

        var statement = statements[0];
        var account = OfxParser.Descendants(statement, "BANKACCTFROM").FirstOrDefault();
        var transactionList = OfxParser.Descendants(statement, "BANKTRANLIST").FirstOrDefault();
        var ledger = OfxParser.Descendants(statement, "LEDGERBAL").FirstOrDefault();
        var institution = OfxParser.Descendants(root, "FI").FirstOrDefault();

        var transactionNodes = transactionList is null ? [] : OfxParser.Descendants(transactionList, "STMTTRN").ToList();
        if (transactionNodes.Count > MaxTransactions)
            throw new InvalidStatementFileException(TooManyTransactionsMessage);

        var transactions = transactionNodes.Select(OfxParser.ReadTransaction).ToList();

        return new OfxStatement(
            BankName: OfxParser.NullIfEmpty(OfxParser.FindValue(institution, "ORG")),
            BankId: OfxParser.NullIfEmpty(OfxParser.FindValue(account, "BANKID")),
            BranchId: OfxParser.NullIfEmpty(OfxParser.FindValue(account, "BRANCHID")),
            AccountId: OfxParser.NullIfEmpty(OfxParser.FindValue(account, "ACCTID")),
            AccountType: OfxParser.NullIfEmpty(OfxParser.FindValue(account, "ACCTTYPE"))?.ToUpperInvariant(),
            PeriodStart: OfxParser.ParseDate(OfxParser.FindValue(transactionList, "DTSTART")),
            PeriodEnd: OfxParser.ParseDate(OfxParser.FindValue(transactionList, "DTEND")),
            LedgerBalance: ledger is null ? null : OfxParser.ParseAmount(OfxParser.FindValue(ledger, "BALAMT")),
            LedgerBalanceDate: OfxParser.ParseDate(OfxParser.FindValue(ledger, "DTASOF")),
            Transactions: transactions);
    }
}
