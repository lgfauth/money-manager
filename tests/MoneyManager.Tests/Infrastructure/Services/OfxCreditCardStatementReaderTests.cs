using System.Text;
using MoneyManager.Domain.Exceptions;
using MoneyManager.Infrastructure.Services.Statements;
using Xunit;

namespace MoneyManager.Tests.Infrastructure.Services;

/// <summary>
/// Faturas OFX sintéticas montadas no teste, no formato do Nubank (nunca arquivos reais).
/// </summary>
public class OfxCreditCardStatementReaderTests
{
    private readonly OfxCreditCardStatementReader _reader = new();

    private const string SgmlHeader =
        "OFXHEADER:100\nDATA:OFXSGML\nVERSION:102\nSECURITY:NONE\nENCODING:USASCII\nCHARSET:1252\n" +
        "COMPRESSION:NONE\nOLDFILEUID:NONE\nNEWFILEUID:NONE\n\n";

    private static string SgmlTransaction(string type, string date, string amount, string fitId, string memo) =>
        "<STMTTRN>\n" +
        $"<TRNTYPE>{type}</TRNTYPE>\n" +
        $"<DTPOSTED>{date}000000[-3:BRT]</DTPOSTED>\n" +
        $"<TRNAMT>{amount}</TRNAMT>\n" +
        $"<FITID>{fitId}</FITID>\n" +
        $"<MEMO>{memo}</MEMO>\n" +
        "</STMTTRN>\n";

    private static string CardBlock(string transactions) =>
        "<CCSTMTTRNRS>\n<TRNUID>1001</TRNUID>\n<STATUS><CODE>0</CODE><SEVERITY>INFO</SEVERITY></STATUS>\n" +
        "<CCSTMTRS>\n<CURDEF>BRL</CURDEF>\n" +
        "<CCACCTFROM>\n<ACCTID>0f6c2b1e-1111-2222-3333-444455556666</ACCTID>\n</CCACCTFROM>\n" +
        "<BANKTRANLIST>\n<DTSTART>20261103000000[-3:BRT]</DTSTART>\n<DTEND>20261203000000[-3:BRT]</DTEND>\n" +
        transactions +
        "</BANKTRANLIST>\n" +
        "<LEDGERBAL>\n<BALAMT>-200.00</BALAMT>\n<DTASOF>20261203000000[-3:BRT]</DTASOF>\n</LEDGERBAL>\n" +
        "</CCSTMTRS>\n</CCSTMTTRNRS>\n";

    private static string SgmlInvoice(string cardBlocks, string org = "<ORG>NU PAGAMENTOS S.A.</ORG>\n<FID>260</FID>") =>
        SgmlHeader +
        "<OFX>\n<SIGNONMSGSRSV1>\n<SONRS>\n<STATUS><CODE>0</CODE><SEVERITY>INFO</SEVERITY></STATUS>\n" +
        "<DTSERVER>20261203</DTSERVER>\n<LANGUAGE>POR</LANGUAGE>\n" +
        $"<FI>\n{org}\n</FI>\n</SONRS>\n</SIGNONMSGSRSV1>\n" +
        "<CREDITCARDMSGSRSV1>\n" + cardBlocks + "</CREDITCARDMSGSRSV1>\n</OFX>\n";

    private static string NubankLikeTransactions() =>
        SgmlTransaction("DEBIT", "20261103", "-120.50", "a1", "Pg *Anhanguera Educaci - Parcela 9/10") +
        SgmlTransaction("CREDIT", "20261105", "350.00", "a2", "Pagamento recebido") +
        SgmlTransaction("DEBIT", "20261110", "-29.90", "a3", "Pix no Crédito") +
        SgmlTransaction("DEBIT", "20261110", "-29.90", "a4", "Pix no Crédito") +
        SgmlTransaction("CREDIT", "20261112", "10,30", "a5", "Estorno de \"Loja X\"");

    // --- Leitura ---

    [Fact]
    public void Read_NubankLikeSgmlInUtf8_ShouldReadIssuerPeriodAndAllTransactions()
    {
        // Arrange — cabeçalho declara 1252, conteúdo em UTF-8, como no arquivo do Nubank
        var content = Encoding.UTF8.GetBytes(SgmlInvoice(CardBlock(NubankLikeTransactions())));

        // Act
        var invoice = _reader.Read(content);

        // Assert
        Assert.Equal("NU PAGAMENTOS S.A.", invoice.IssuerName);
        Assert.Equal(Utc(2026, 11, 3), invoice.PeriodStart);
        Assert.Equal(Utc(2026, 12, 3), invoice.PeriodEnd);
        Assert.Equal(5, invoice.Transactions.Count);

        var installment = invoice.Transactions[0];
        Assert.Equal(Utc(2026, 11, 3), installment.Date);
        Assert.Equal(-120.50m, installment.Amount);
        Assert.Equal("Pg *Anhanguera Educaci - Parcela 9/10", installment.Description);
        Assert.Equal("a1", installment.FitId);
        Assert.Equal("DEBIT", installment.BankType);

        var payment = invoice.Transactions[1];
        Assert.Equal(350m, payment.Amount);
        Assert.Equal("CREDIT", payment.BankType);
        Assert.Equal("Pagamento recebido", payment.Description);

        Assert.Equal(10.30m, invoice.Transactions[4].Amount);
        Assert.Equal("Estorno de \"Loja X\"", invoice.Transactions[4].Description);
    }

    [Fact]
    public void Read_RepeatedTransactionsOnSameDay_ShouldKeepBoth()
    {
        // Arrange
        var content = Encoding.UTF8.GetBytes(SgmlInvoice(CardBlock(NubankLikeTransactions())));

        // Act
        var invoice = _reader.Read(content);

        // Assert
        var repeated = invoice.Transactions.Where(t => t.Description == "Pix no Crédito").ToList();
        Assert.Equal(2, repeated.Count);
        Assert.All(repeated, t => Assert.Equal(-29.90m, t.Amount));
        Assert.All(repeated, t => Assert.Equal(Utc(2026, 11, 10), t.Date));
        Assert.Equal(["a3", "a4"], repeated.Select(t => t.FitId));
    }

    [Fact]
    public void Read_XmlInvoice_ShouldReadTransactionsWithNameAndMemo()
    {
        // Arrange
        var xml =
            "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" +
            "<?OFX OFXHEADER=\"200\" VERSION=\"211\" SECURITY=\"NONE\" OLDFILEUID=\"NONE\" NEWFILEUID=\"NONE\"?>\n" +
            "<OFX><SIGNONMSGSRSV1><SONRS><FI><FID>341</FID></FI></SONRS></SIGNONMSGSRSV1>" +
            "<CREDITCARDMSGSRSV1><CCSTMTTRNRS><CCSTMTRS><CURDEF>BRL</CURDEF>" +
            "<CCACCTFROM><ACCTID>1234</ACCTID></CCACCTFROM>" +
            "<BANKTRANLIST><DTSTART>20261001</DTSTART><DTEND>20261031</DTEND>" +
            "<STMTTRN><TRNTYPE>DEBIT</TRNTYPE><DTUSER>20261015</DTUSER><TRNAMT>-55.00</TRNAMT><FITID>x1</FITID>" +
            "<NAME>FARMÁCIA</NAME><MEMO>Parcela 1/3</MEMO></STMTTRN>" +
            "</BANKTRANLIST></CCSTMTRS></CCSTMTTRNRS></CREDITCARDMSGSRSV1></OFX>";

        // Act
        var invoice = _reader.Read(Encoding.UTF8.GetBytes(xml));

        // Assert
        Assert.Equal("341", invoice.IssuerName);
        Assert.Equal(Utc(2026, 10, 1), invoice.PeriodStart);
        var transaction = Assert.Single(invoice.Transactions);
        Assert.Equal(Utc(2026, 10, 15), transaction.Date);
        Assert.Equal(-55m, transaction.Amount);
        Assert.Equal("FARMÁCIA - Parcela 1/3", transaction.Description);
    }

    [Fact]
    public void Read_WithoutInstitution_ShouldLeaveIssuerEmpty()
    {
        // Arrange
        var content = Encoding.UTF8.GetBytes(SgmlInvoice(
            CardBlock(SgmlTransaction("DEBIT", "20261110", "-1", "a1", "X")), org: ""));

        // Act
        var invoice = _reader.Read(content);

        // Assert
        Assert.Null(invoice.IssuerName);
    }

    [Fact]
    public void Read_ZeroOrInvalidAmount_ShouldKeepTransactionWithZero()
    {
        // Arrange
        var content = Encoding.UTF8.GetBytes(SgmlInvoice(CardBlock(
            SgmlTransaction("DEBIT", "20261110", "0.00", "a1", "Ajuste") +
            SgmlTransaction("DEBIT", "20261111", "N/D", "a2", "Sem valor"))));

        // Act
        var invoice = _reader.Read(content);

        // Assert
        Assert.Equal(2, invoice.Transactions.Count);
        Assert.All(invoice.Transactions, t => Assert.Equal(0m, t.Amount));
    }

    // --- Recusas ---

    [Fact]
    public void Read_BankStatement_ShouldBeRejectedPointingToStatementImport()
    {
        // Arrange
        var content = Encoding.UTF8.GetBytes(SgmlHeader +
            "<OFX><BANKMSGSRSV1><STMTTRNRS><STMTRS><CURDEF>BRL<BANKACCTFROM><ACCTID>1</BANKACCTFROM>" +
            "<BANKTRANLIST><STMTTRN><TRNTYPE>DEBIT<DTPOSTED>20261101<TRNAMT>-5<FITID>1<NAME>X</STMTTRN>" +
            "</BANKTRANLIST></STMTRS></STMTTRNRS></BANKMSGSRSV1></OFX>");

        // Act
        var ex = Assert.Throws<InvalidInvoiceFileException>(() => _reader.Read(content));

        // Assert
        Assert.Equal(OfxCreditCardStatementReader.BankStatementMessage, ex.Message);
    }

    [Fact]
    public void Read_MoreThanOneCard_ShouldBeRejected()
    {
        // Arrange
        var block = CardBlock(SgmlTransaction("DEBIT", "20261110", "-1", "a1", "X"));
        var content = Encoding.UTF8.GetBytes(SgmlInvoice(block + block));

        // Act
        var ex = Assert.Throws<InvalidInvoiceFileException>(() => _reader.Read(content));

        // Assert
        Assert.Equal(OfxCreditCardStatementReader.MultipleCardsMessage, ex.Message);
    }

    [Fact]
    public void Read_WithoutCardBlock_ShouldBeRejected()
    {
        // Arrange
        var content = Encoding.UTF8.GetBytes(SgmlHeader +
            "<OFX><SIGNONMSGSRSV1><SONRS><STATUS><CODE>0</STATUS></SONRS></SIGNONMSGSRSV1></OFX>");

        // Act
        var ex = Assert.Throws<InvalidInvoiceFileException>(() => _reader.Read(content));

        // Assert
        Assert.Equal(OfxCreditCardStatementReader.NoStatementMessage, ex.Message);
    }

    [Fact]
    public void Read_WithoutTransactions_ShouldBeRejected()
    {
        // Arrange
        var content = Encoding.UTF8.GetBytes(SgmlInvoice(CardBlock("")));

        // Act
        var ex = Assert.Throws<InvalidInvoiceFileException>(() => _reader.Read(content));

        // Assert
        Assert.Equal(OfxCreditCardStatementReader.NoTransactionsMessage, ex.Message);
    }

    [Fact]
    public void Read_MoreThanMaxTransactions_ShouldBeRejected()
    {
        // Arrange
        var sb = new StringBuilder();
        for (var i = 0; i <= OfxStatementReader.MaxTransactions; i++)
            sb.Append("<STMTTRN><TRNTYPE>DEBIT<DTPOSTED>20261101<TRNAMT>-1<FITID>").Append(i).Append("<MEMO>X</STMTTRN>");
        var content = Encoding.ASCII.GetBytes(SgmlInvoice(CardBlock(sb.ToString())));

        // Act
        var ex = Assert.Throws<InvalidInvoiceFileException>(() => _reader.Read(content));

        // Assert
        Assert.Equal(OfxCreditCardStatementReader.TooManyTransactionsMessage, ex.Message);
    }

    [Fact]
    public void Read_WithDtd_ShouldBeRejected()
    {
        // Arrange
        var xml = "<?xml version=\"1.0\"?>\n<!DOCTYPE OFX [<!ENTITY xxe SYSTEM \"file:///etc/passwd\">]>\n" +
                  "<OFX><CREDITCARDMSGSRSV1><CCSTMTTRNRS><CCSTMTRS><BANKTRANLIST>" +
                  "<STMTTRN><TRNAMT>-1</TRNAMT><MEMO>&xxe;</MEMO></STMTTRN>" +
                  "</BANKTRANLIST></CCSTMTRS></CCSTMTTRNRS></CREDITCARDMSGSRSV1></OFX>";

        // Act
        var ex = Assert.Throws<InvalidInvoiceFileException>(() => _reader.Read(Encoding.UTF8.GetBytes(xml)));

        // Assert
        Assert.Equal(OfxCreditCardStatementReader.DtdMessage, ex.Message);
    }

    [Fact]
    public void Read_FileAboveSizeLimit_ShouldBeRejected()
    {
        // Arrange
        var content = new byte[OfxStatementReader.MaxBytes + 1];

        // Act
        var ex = Assert.Throws<InvalidInvoiceFileException>(() => _reader.Read(content));

        // Assert
        Assert.Equal(OfxCreditCardStatementReader.TooLargeMessage, ex.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("%PDF-1.7 qualquer coisa")]
    [InlineData("<?xml version=\"1.0\"?><OFX><CREDITCARDMSGSRSV1></OFX>")]
    public void Read_InvalidContent_ShouldBeRejectedAsInvalid(string text)
    {
        // Act
        var ex = Assert.Throws<InvalidInvoiceFileException>(() => _reader.Read(Encoding.UTF8.GetBytes(text)));

        // Assert
        Assert.Equal(OfxCreditCardStatementReader.InvalidFileMessage, ex.Message);
    }

    [Fact]
    public void StatementReader_WithCardInvoice_ShouldStillRejectWithCurrentMessage()
    {
        // Arrange
        var content = Encoding.UTF8.GetBytes(SgmlInvoice(CardBlock(NubankLikeTransactions())));

        // Act
        var ex = Assert.Throws<InvalidStatementFileException>(() => new OfxStatementReader().Read(content));

        // Assert
        Assert.Equal(OfxStatementReader.CreditCardStatementMessage, ex.Message);
    }

    private static DateTime Utc(int year, int month, int day) => new(year, month, day, 0, 0, 0, DateTimeKind.Utc);
}
