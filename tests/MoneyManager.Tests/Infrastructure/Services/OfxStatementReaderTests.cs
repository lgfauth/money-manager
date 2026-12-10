using System.Text;
using MoneyManager.Domain.Exceptions;
using MoneyManager.Infrastructure.Services.Statements;
using Xunit;

namespace MoneyManager.Tests.Infrastructure.Services;

/// <summary>
/// Extratos OFX sintéticos montados no teste (nunca extratos reais).
/// </summary>
public class OfxStatementReaderTests
{
    private readonly OfxStatementReader _reader = new();

    private static readonly Encoding Windows1252 = CreateWindows1252();

    private static Encoding CreateWindows1252()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(1252);
    }

    private const string SgmlHeader =
        "OFXHEADER:100\r\nDATA:OFXSGML\r\nVERSION:102\r\nSECURITY:NONE\r\nENCODING:USASCII\r\nCHARSET:1252\r\n" +
        "COMPRESSION:NONE\r\nOLDFILEUID:NONE\r\nNEWFILEUID:NONE\r\n\r\n";

    private static string SgmlTransaction(string type, string date, string amount, string fitId, string? name = null, string? memo = null) =>
        "<STMTTRN>\r\n" +
        $"<TRNTYPE>{type}\r\n" +
        $"<DTPOSTED>{date}\r\n" +
        $"<TRNAMT>{amount}\r\n" +
        $"<FITID>{fitId}\r\n" +
        (name is null ? "" : $"<NAME>{name}\r\n") +
        (memo is null ? "" : $"<MEMO>{memo}\r\n") +
        "</STMTTRN>\r\n";

    private static string SgmlBody(string transactions, string ledger = "<LEDGERBAL><BALAMT>1500.25<DTASOF>20261130120000[-3:BRT]</LEDGERBAL>") =>
        "<OFX>\r\n" +
        "<SIGNONMSGSRSV1><SONRS><STATUS><CODE>0<SEVERITY>INFO</STATUS><DTSERVER>20261201<LANGUAGE>POR" +
        "<FI><ORG>Banco Exemplo<FID>999</FI></SONRS></SIGNONMSGSRSV1>\r\n" +
        "<BANKMSGSRSV1>\r\n<STMTTRNRS>\r\n<TRNUID>1\r\n<STATUS><CODE>0<SEVERITY>INFO</STATUS>\r\n" +
        "<STMTRS>\r\n<CURDEF>BRL\r\n" +
        "<BANKACCTFROM>\r\n<BANKID>0341\r\n<BRANCHID>1234\r\n<ACCTID>56789-0\r\n<ACCTTYPE>CHECKING\r\n</BANKACCTFROM>\r\n" +
        "<BANKTRANLIST>\r\n<DTSTART>20260901\r\n<DTEND>20261130\r\n" +
        transactions +
        "</BANKTRANLIST>\r\n" +
        ledger + "\r\n" +
        "</STMTRS>\r\n</STMTTRNRS>\r\n</BANKMSGSRSV1>\r\n</OFX>\r\n";

    private static string XmlStatement(string transactions, string encoding = "UTF-8") =>
        $"<?xml version=\"1.0\" encoding=\"{encoding}\" standalone=\"no\"?>\n" +
        "<?OFX OFXHEADER=\"200\" VERSION=\"211\" SECURITY=\"NONE\" OLDFILEUID=\"NONE\" NEWFILEUID=\"NONE\"?>\n" +
        "<OFX><BANKMSGSRSV1><STMTTRNRS><TRNUID>1</TRNUID><STMTRS><CURDEF>BRL</CURDEF>" +
        "<BANKACCTFROM><BANKID>0001</BANKID><BRANCHID>0001</BRANCHID><ACCTID>111</ACCTID><ACCTTYPE>SAVINGS</ACCTTYPE></BANKACCTFROM>" +
        "<BANKTRANLIST><DTSTART>20261001000000</DTSTART><DTEND>20261031235959</DTEND>" +
        transactions +
        "</BANKTRANLIST><LEDGERBAL><BALAMT>-10.50</BALAMT><DTASOF>20261031</DTASOF></LEDGERBAL>" +
        "</STMTRS></STMTTRNRS></BANKMSGSRSV1></OFX>";

    private static string XmlTransaction(string date, string amount, string fitId, string name, string? memo = null) =>
        $"<STMTTRN><TRNTYPE>DEBIT</TRNTYPE><DTPOSTED>{date}</DTPOSTED><TRNAMT>{amount}</TRNAMT><FITID>{fitId}</FITID>" +
        $"<NAME>{name}</NAME>" + (memo is null ? "" : $"<MEMO>{memo}</MEMO>") + "</STMTTRN>";

    // --- Leitura ---

    [Fact]
    public void Read_SgmlStatementInWindows1252_ShouldReadAccountPeriodBalanceAndTransactions()
    {
        // Arrange
        var body = SgmlBody(
            SgmlTransaction("DEBIT", "20261103120000[-3:BRT]", "-45.90", "F1", memo: "COMPRA CARTÃO PADARIA SÃO JOÃO") +
            SgmlTransaction("CREDIT", "20261105", "3500.00", "F2", name: "SALÁRIO"));
        var content = Windows1252.GetBytes(SgmlHeader + body);

        // Act
        var statement = _reader.Read(content);

        // Assert
        Assert.Equal("Banco Exemplo", statement.BankName);
        Assert.Equal("0341", statement.BankId);
        Assert.Equal("1234", statement.BranchId);
        Assert.Equal("56789-0", statement.AccountId);
        Assert.Equal("CHECKING", statement.AccountType);
        Assert.Equal(Utc(2026, 9, 1), statement.PeriodStart);
        Assert.Equal(Utc(2026, 11, 30), statement.PeriodEnd);
        Assert.Equal(1500.25m, statement.LedgerBalance);
        Assert.Equal(Utc(2026, 11, 30), statement.LedgerBalanceDate);
        Assert.Equal(2, statement.Transactions.Count);

        var debit = statement.Transactions[0];
        Assert.Equal(Utc(2026, 11, 3), debit.Date);
        Assert.Equal(-45.90m, debit.Amount);
        Assert.Equal("COMPRA CARTÃO PADARIA SÃO JOÃO", debit.Description);
        Assert.Equal("F1", debit.FitId);
        Assert.Equal("DEBIT", debit.BankType);

        var credit = statement.Transactions[1];
        Assert.Equal(3500m, credit.Amount);
        Assert.Equal("SALÁRIO", credit.Description);
    }

    [Fact]
    public void Read_XmlStatementInUtf8_ShouldProduceSameAccentedDescriptionAsSgml()
    {
        // Arrange
        var xml = XmlStatement(XmlTransaction("20261015", "-45.90", "X1", "COMPRA CARTÃO PADARIA SÃO JOÃO"));
        var sgml = SgmlHeader + SgmlBody(SgmlTransaction("DEBIT", "20261015", "-45.90", "X1", name: "COMPRA CARTÃO PADARIA SÃO JOÃO"));

        // Act
        var fromXml = _reader.Read(Encoding.UTF8.GetBytes(xml));
        var fromSgml = _reader.Read(Windows1252.GetBytes(sgml));

        // Assert
        Assert.Equal("SAVINGS", fromXml.AccountType);
        Assert.Equal(Utc(2026, 10, 1), fromXml.PeriodStart);
        Assert.Equal(Utc(2026, 10, 31), fromXml.PeriodEnd);
        Assert.Equal(-10.50m, fromXml.LedgerBalance);
        Assert.Equal(fromSgml.Transactions[0].Description, fromXml.Transactions[0].Description);
        Assert.Equal(fromSgml.Transactions[0].Date, fromXml.Transactions[0].Date);
        Assert.Equal(fromSgml.Transactions[0].Amount, fromXml.Transactions[0].Amount);
    }

    [Fact]
    public void Read_XmlWithUtf8BomAndLeadingWhitespace_ShouldBeRead()
    {
        // Arrange
        var bytes = Encoding.UTF8.GetPreamble()
            .Concat(Encoding.UTF8.GetBytes("\n  " + XmlStatement(XmlTransaction("20261015", "-1.00", "X1", "TARIFA"))))
            .ToArray();

        // Act
        var statement = _reader.Read(bytes);

        // Assert
        Assert.Equal("TARIFA", Assert.Single(statement.Transactions).Description);
    }

    [Fact]
    public void Read_DeclaredUtf8ButWindows1252Bytes_ShouldFallBackToWindows1252()
    {
        // Arrange — banco declara UTF-8, mas grava em 1252
        var xml = XmlStatement(XmlTransaction("20261015", "-10.00", "X1", "AÇOUGUE"));

        // Act
        var statement = _reader.Read(Windows1252.GetBytes(xml));

        // Assert
        Assert.Equal("AÇOUGUE", Assert.Single(statement.Transactions).Description);
    }

    [Fact]
    public void Read_SgmlWithoutCharsetInUtf8_ShouldDecodeAsUtf8()
    {
        // Arrange
        var header = SgmlHeader.Replace("CHARSET:1252", "CHARSET:NONE").Replace("ENCODING:USASCII", "ENCODING:UTF-8");
        var content = Encoding.UTF8.GetBytes(header + SgmlBody(SgmlTransaction("DEBIT", "20261101", "-5", "F1", name: "PÃO DE AÇÚCAR")));

        // Act
        var statement = _reader.Read(content);

        // Assert
        Assert.Equal("PÃO DE AÇÚCAR", Assert.Single(statement.Transactions).Description);
    }

    [Fact]
    public void Read_SgmlDeclaring1252ButWrittenInUtf8_ShouldDecodeAsUtf8()
    {
        // Arrange — como o Nubank: cabeçalho CHARSET:1252, conteúdo gravado em UTF-8
        var content = Encoding.UTF8.GetBytes(SgmlHeader + SgmlBody(
            SgmlTransaction("DEBIT", "20261101", "-5", "F1", memo: "Pix no Crédito - PADARIA SÃO JOÃO")));

        // Act
        var statement = _reader.Read(content);

        // Assert
        Assert.Equal("Pix no Crédito - PADARIA SÃO JOÃO", Assert.Single(statement.Transactions).Description);
    }

    [Fact]
    public void Read_XmlDeclaringWindows1252ButWrittenInUtf8_ShouldDecodeAsUtf8()
    {
        // Arrange
        var xml = XmlStatement(XmlTransaction("20261015", "-10.00", "X1", "AÇOUGUE BOM PREÇO"), encoding: "windows-1252");

        // Act
        var statement = _reader.Read(Encoding.UTF8.GetBytes(xml));

        // Assert
        Assert.Equal("AÇOUGUE BOM PREÇO", Assert.Single(statement.Transactions).Description);
    }

    [Fact]
    public void Read_SgmlInRealWindows1252_ShouldKeepWindows1252()
    {
        // Arrange — bytes 1252 isolados (ex.: 0xC3 de "Ã" seguido de espaço) são inválidos em UTF-8
        var content = Windows1252.GetBytes(SgmlHeader + SgmlBody(
            SgmlTransaction("DEBIT", "20261101", "-5", "F1", name: "CAFÉ IRMÃ ALÉM – “AÇÃO”")));

        // Act
        var statement = _reader.Read(content);

        // Assert
        Assert.Equal("CAFÉ IRMÃ ALÉM – “AÇÃO”", Assert.Single(statement.Transactions).Description);
    }

    [Fact]
    public void Read_SgmlWithUtf16Bom_ShouldDecodeByBom()
    {
        // Arrange
        var text = SgmlHeader + SgmlBody(SgmlTransaction("DEBIT", "20261101", "-5", "F1", name: "FARMÁCIA"));
        var bytes = Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes(text)).ToArray();

        // Act
        var statement = _reader.Read(bytes);

        // Assert
        Assert.Equal("FARMÁCIA", Assert.Single(statement.Transactions).Description);
    }

    [Fact]
    public void Decode_AsciiOnlyContent_ShouldBeUnchanged()
    {
        // Arrange
        const string text = "OFXHEADER:100\r\nCHARSET:1252\r\n\r\n<OFX><NAME>PADARIA</OFX>";

        // Act
        var decoded = OfxParser.Decode(Encoding.ASCII.GetBytes(text));

        // Assert
        Assert.Equal(text, decoded);
    }

    [Fact]
    public void Read_SgmlWithClosingTagsOnElements_ShouldBeRead()
    {
        // Arrange — alguns bancos fecham todos os elementos mesmo no OFX 1.x
        var transaction =
            "<STMTTRN><TRNTYPE>CREDIT</TRNTYPE><DTPOSTED>20261102</DTPOSTED><TRNAMT>100.00</TRNAMT>" +
            "<FITID>C1</FITID><MEMO>PIX RECEBIDO</MEMO></STMTTRN>";
        var content = Windows1252.GetBytes(SgmlHeader + SgmlBody(transaction));

        // Act
        var statement = _reader.Read(content);

        // Assert
        var item = Assert.Single(statement.Transactions);
        Assert.Equal(100m, item.Amount);
        Assert.Equal("PIX RECEBIDO", item.Description);
        Assert.Equal("C1", item.FitId);
    }

    [Fact]
    public void Read_SgmlEmptyElementWithoutClosingTag_ShouldStillReadSiblingFields()
    {
        // Arrange — <MEMO> vazio e sem fechamento antes do FITID
        var transaction =
            "<STMTTRN>\r\n<TRNTYPE>DEBIT\r\n<DTPOSTED>20261102\r\n<TRNAMT>-7.50\r\n<NAME>BANCA\r\n<MEMO>\r\n<FITID>E1\r\n</STMTTRN>\r\n" +
            SgmlTransaction("DEBIT", "20261103", "-8.00", "E2", name: "CAFÉ");
        var content = Windows1252.GetBytes(SgmlHeader + SgmlBody(transaction));

        // Act
        var statement = _reader.Read(content);

        // Assert
        Assert.Equal(2, statement.Transactions.Count);
        Assert.Equal("E1", statement.Transactions[0].FitId);
        Assert.Equal("BANCA", statement.Transactions[0].Description);
        Assert.Equal("E2", statement.Transactions[1].FitId);
    }

    [Fact]
    public void Read_SgmlWithEntities_ShouldDecodeThem()
    {
        // Arrange
        var content = Windows1252.GetBytes(SgmlHeader + SgmlBody(SgmlTransaction("DEBIT", "20261101", "-5", "F1", name: "M&amp;M LTDA &#233;")));

        // Act
        var statement = _reader.Read(content);

        // Assert
        Assert.Equal("M&M LTDA é", Assert.Single(statement.Transactions).Description);
    }

    [Fact]
    public void Read_WithoutLedgerBalanceAndPeriod_ShouldLeaveThemNull()
    {
        // Arrange
        var body = SgmlBody(SgmlTransaction("DEBIT", "20261101", "-5", "F1", name: "X"), ledger: "")
            .Replace("<DTSTART>20260901\r\n<DTEND>20261130\r\n", "");
        var content = Windows1252.GetBytes(SgmlHeader + body);

        // Act
        var statement = _reader.Read(content);

        // Assert
        Assert.Null(statement.PeriodStart);
        Assert.Null(statement.PeriodEnd);
        Assert.Null(statement.LedgerBalance);
        Assert.Null(statement.LedgerBalanceDate);
    }

    [Fact]
    public void Read_SgmlWithoutHeader_ShouldDecideByContent()
    {
        // Arrange — arquivo com extensão ou MIME qualquer, sem cabeçalho OFXHEADER
        var content = Windows1252.GetBytes(SgmlBody(SgmlTransaction("DEBIT", "20261101", "-5", "F1", name: "X")));

        // Act
        var statement = _reader.Read(content);

        // Assert
        Assert.Single(statement.Transactions);
    }

    [Fact]
    public void Read_EmptyStatement_ShouldReturnNoTransactions()
    {
        // Act
        var statement = _reader.Read(Windows1252.GetBytes(SgmlHeader + SgmlBody("")));

        // Assert
        Assert.Empty(statement.Transactions);
    }

    [Fact]
    public void Read_TransactionWithoutPostedDate_ShouldUseUserDateOrNull()
    {
        // Arrange
        var withUserDate = "<STMTTRN><TRNTYPE>DEBIT<DTUSER>20261104<TRNAMT>-1<FITID>U1<NAME>A</STMTTRN>";
        var withoutDate = "<STMTTRN><TRNTYPE>DEBIT<DTPOSTED>2026-11<TRNAMT>-1<FITID>U2<NAME>B</STMTTRN>";
        var content = Windows1252.GetBytes(SgmlHeader + SgmlBody(withUserDate + withoutDate));

        // Act
        var statement = _reader.Read(content);

        // Assert
        Assert.Equal(Utc(2026, 11, 4), statement.Transactions[0].Date);
        Assert.Null(statement.Transactions[1].Date);
    }

    // --- Valores, datas e descrição ---

    [Theory]
    [InlineData("-45.90", -45.90)]
    [InlineData("-45,90", -45.90)]
    [InlineData("+1500.00", 1500)]
    [InlineData("1.234,56", 1234.56)]
    [InlineData("1,234.56", 1234.56)]
    [InlineData("0", 0)]
    [InlineData(" -10 ", -10)]
    public void ParseAmount_ShouldAcceptDotOrCommaDecimal(string value, double expected)
    {
        // Act
        var amount = OfxParser.ParseAmount(value);

        // Assert
        Assert.Equal((decimal)expected, amount);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData(null)]
    public void ParseAmount_WithInvalidValue_ShouldReturnNull(string? value)
    {
        // Act & Assert
        Assert.Null(OfxParser.ParseAmount(value));
    }

    [Fact]
    public void Read_TransactionWithInvalidAmount_ShouldKeepZero()
    {
        // Arrange
        var content = Windows1252.GetBytes(SgmlHeader + SgmlBody(SgmlTransaction("DEBIT", "20261101", "N/D", "F1", name: "X")));

        // Act
        var statement = _reader.Read(content);

        // Assert
        Assert.Equal(0m, Assert.Single(statement.Transactions).Amount);
    }

    [Theory]
    [InlineData("20261103", 2026, 11, 3)]
    [InlineData("20261103235959", 2026, 11, 3)]
    [InlineData("20261103235959.000[-3:BRT]", 2026, 11, 3)]
    [InlineData("20261103000000[+9:JST]", 2026, 11, 3)]
    public void ParseDate_ShouldKeepCalendarDayWithoutTimezoneConversion(string value, int year, int month, int day)
    {
        // Act
        var date = OfxParser.ParseDate(value);

        // Assert
        Assert.Equal(Utc(year, month, day), date);
        Assert.Equal(DateTimeKind.Utc, date!.Value.Kind);
    }

    [Theory]
    [InlineData("2026")]
    [InlineData("20261340")]
    [InlineData("")]
    public void ParseDate_WithInvalidValue_ShouldReturnNull(string value)
    {
        // Act & Assert
        Assert.Null(OfxParser.ParseDate(value));
    }

    [Theory]
    [InlineData("PADARIA", null, "PADARIA")]
    [InlineData(null, "PIX RECEBIDO", "PIX RECEBIDO")]
    [InlineData("PIX", "PIX RECEBIDO JOAO", "PIX RECEBIDO JOAO")]
    [InlineData("PIX RECEBIDO JOAO", "pix recebido", "PIX RECEBIDO JOAO")]
    [InlineData("PIX ENVIADO", "MARIA  SILVA", "PIX ENVIADO - MARIA SILVA")]
    [InlineData("  TED   ENVIADA ", "", "TED ENVIADA")]
    public void BuildDescription_ShouldCombineNameAndMemo(string? name, string? memo, string expected)
    {
        // Act & Assert
        Assert.Equal(expected, OfxParser.BuildDescription(name, memo));
    }

    [Fact]
    public void BuildDescription_LongerThanLimit_ShouldBeCut()
    {
        // Act
        var description = OfxParser.BuildDescription(new string('A', 600), null);

        // Assert
        Assert.Equal(OfxStatementReader.MaxDescriptionLength, description.Length);
    }

    // --- Recusas ---

    [Fact]
    public void Read_CreditCardStatement_ShouldBeRejectedPointingToInvoiceImport()
    {
        // Arrange
        var content = Encoding.UTF8.GetBytes(SgmlHeader +
            "<OFX><CREDITCARDMSGSRSV1><CCSTMTTRNRS><CCSTMTRS><CURDEF>BRL<CCACCTFROM><ACCTID>1234</CCACCTFROM>" +
            "<BANKTRANLIST></BANKTRANLIST></CCSTMTRS></CCSTMTTRNRS></CREDITCARDMSGSRSV1></OFX>");

        // Act
        var ex = Assert.Throws<InvalidStatementFileException>(() => _reader.Read(content));

        // Assert
        Assert.Equal(OfxStatementReader.CreditCardStatementMessage, ex.Message);
    }

    [Fact]
    public void Read_MoreThanOneAccount_ShouldBeRejected()
    {
        // Arrange
        var single = SgmlBody(SgmlTransaction("DEBIT", "20261101", "-5", "F1", name: "X"));
        var statementBlock = single[single.IndexOf("<STMTTRNRS>", StringComparison.Ordinal)..(single.IndexOf("</STMTTRNRS>", StringComparison.Ordinal) + "</STMTTRNRS>".Length)];
        var twoAccounts = single.Replace(statementBlock, statementBlock + statementBlock);

        // Act
        var ex = Assert.Throws<InvalidStatementFileException>(() => _reader.Read(Windows1252.GetBytes(SgmlHeader + twoAccounts)));

        // Assert
        Assert.Equal(OfxStatementReader.MultipleAccountsMessage, ex.Message);
    }

    [Fact]
    public void Read_WithoutStatement_ShouldBeRejected()
    {
        // Arrange
        var content = Encoding.UTF8.GetBytes(SgmlHeader + "<OFX><SIGNONMSGSRSV1><SONRS><STATUS><CODE>0</STATUS></SONRS></SIGNONMSGSRSV1></OFX>");

        // Act
        var ex = Assert.Throws<InvalidStatementFileException>(() => _reader.Read(content));

        // Assert
        Assert.Equal(OfxStatementReader.NoStatementMessage, ex.Message);
    }

    [Fact]
    public void Read_MoreThanMaxTransactions_ShouldBeRejected()
    {
        // Arrange
        var sb = new StringBuilder();
        for (var i = 0; i <= OfxStatementReader.MaxTransactions; i++)
            sb.Append("<STMTTRN><TRNTYPE>DEBIT<DTPOSTED>20261101<TRNAMT>-1<FITID>").Append(i).Append("<NAME>X</STMTTRN>");
        var content = Encoding.ASCII.GetBytes(SgmlHeader + SgmlBody(sb.ToString()));

        // Act
        var ex = Assert.Throws<InvalidStatementFileException>(() => _reader.Read(content));

        // Assert
        Assert.Equal(OfxStatementReader.TooManyTransactionsMessage, ex.Message);
    }

    [Fact]
    public void Read_XmlWithDtd_ShouldBeRejected()
    {
        // Arrange
        var xml = XmlStatement(XmlTransaction("20261015", "-1.00", "X1", "&xxe;"))
            .Replace("<?OFX", "<!DOCTYPE OFX [<!ENTITY xxe SYSTEM \"file:///etc/passwd\">]>\n<?OFX");

        // Act
        var ex = Assert.Throws<InvalidStatementFileException>(() => _reader.Read(Encoding.UTF8.GetBytes(xml)));

        // Assert
        Assert.Equal(OfxStatementReader.DtdMessage, ex.Message);
    }

    [Fact]
    public void Read_MalformedXml_ShouldBeRejectedAsInvalid()
    {
        // Arrange
        var xml = XmlStatement(XmlTransaction("20261015", "-1.00", "X1", "A")).Replace("</BANKTRANLIST>", "");

        // Act
        var ex = Assert.Throws<InvalidStatementFileException>(() => _reader.Read(Encoding.UTF8.GetBytes(xml)));

        // Assert
        Assert.Equal(OfxStatementReader.InvalidFileMessage, ex.Message);
    }

    [Theory]
    [InlineData("Data;Descrição;Valor\n01/11/2026;PADARIA;-10,00")]
    [InlineData("%PDF-1.7 qualquer coisa")]
    [InlineData("<html><body>OFX</body></html>")]
    public void Read_NonOfxContent_ShouldBeRejectedAsInvalid(string text)
    {
        // Act
        var ex = Assert.Throws<InvalidStatementFileException>(() => _reader.Read(Encoding.UTF8.GetBytes(text)));

        // Assert
        Assert.Equal(OfxStatementReader.InvalidFileMessage, ex.Message);
    }

    [Fact]
    public void Read_EmptyFile_ShouldBeRejectedAsInvalid()
    {
        // Act & Assert
        var ex = Assert.Throws<InvalidStatementFileException>(() => _reader.Read([]));
        Assert.Equal(OfxStatementReader.InvalidFileMessage, ex.Message);
    }

    [Fact]
    public void Read_FileAboveSizeLimit_ShouldBeRejected()
    {
        // Arrange
        var content = new byte[OfxStatementReader.MaxBytes + 1];

        // Act
        var ex = Assert.Throws<InvalidStatementFileException>(() => _reader.Read(content));

        // Assert
        Assert.Equal(OfxStatementReader.TooLargeMessage, ex.Message);
    }

    private static DateTime Utc(int year, int month, int day) => new(year, month, day, 0, 0, 0, DateTimeKind.Utc);
}
