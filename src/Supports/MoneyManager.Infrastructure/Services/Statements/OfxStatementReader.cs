using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using MoneyManager.Application.Services;
using MoneyManager.Domain.Exceptions;

namespace MoneyManager.Infrastructure.Services.Statements;

/// <summary>
/// Leitor nativo de OFX de conta, todo em memória e sem pacote externo. Aceita OFX 1.x (SGML, cabeçalho
/// <c>OFXHEADER:100</c>, elementos sem tag de fechamento) e OFX 2.x (XML). O formato é decidido pelo conteúdo,
/// nunca pela extensão ou pelo MIME. A variante XML é lida sem DTD e sem resolver entidades externas; qualquer
/// declaração de DTD ou entidade recusa o arquivo.
/// </summary>
public partial class OfxStatementReader : IOfxStatementReader
{
    public const long MaxBytes = 5L * 1024 * 1024;
    public const int MaxTransactions = 5_000;
    public const int MaxDescriptionLength = 500;
    private const long MaxXmlCharacters = 20L * 1024 * 1024;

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

    private static readonly Encoding StrictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private static readonly Encoding Windows1252;

    static OfxStatementReader()
    {
        // Windows-1252 é o CHARSET mais comum nos OFX de bancos brasileiros; o provedor faz parte do runtime
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        Windows1252 = Encoding.GetEncoding(1252);
    }

    public OfxStatement Read(byte[] content)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (content.Length == 0)
            throw new InvalidStatementFileException(InvalidFileMessage);
        if (content.Length > MaxBytes)
            throw new InvalidStatementFileException(TooLargeMessage);

        var text = Decode(content);

        if (DtdPattern().IsMatch(text))
            throw new InvalidStatementFileException(DtdMessage);

        var ofxStart = text.IndexOf("<OFX>", StringComparison.OrdinalIgnoreCase);
        if (ofxStart < 0)
            throw new InvalidStatementFileException(InvalidFileMessage);

        var root = IsXml(text, ofxStart) ? ParseXml(text) : ParseSgml(text, ofxStart);
        if (root is null || !root.Name.Equals("OFX", StringComparison.Ordinal))
            throw new InvalidStatementFileException(InvalidFileMessage);

        return Extract(root);
    }

    // --- Codificação ---

    /// <summary>
    /// Texto do arquivo: BOM manda; depois a declaração (CHARSET/ENCODING do cabeçalho SGML ou
    /// <c>encoding</c> da declaração XML) — Windows-1252/ISO-8859-1 são lidos como Windows-1252; nos demais
    /// casos tenta UTF-8 estrito e, se houver byte inválido, cai para Windows-1252.
    /// </summary>
    internal static string Decode(byte[] content)
    {
        if (content.Length >= 3 && content[0] == 0xEF && content[1] == 0xBB && content[2] == 0xBF)
            return Encoding.UTF8.GetString(content, 3, content.Length - 3);
        if (content.Length >= 2 && ((content[0] == 0xFF && content[1] == 0xFE) || (content[0] == 0xFE && content[1] == 0xFF)))
        {
            using var reader = new StreamReader(new MemoryStream(content, writable: false), detectEncodingFromByteOrderMarks: true);
            return reader.ReadToEnd();
        }

        // O cabeçalho é ASCII; Latin1 lê qualquer byte sem falhar, só para procurar a declaração
        var prolog = Encoding.Latin1.GetString(content, 0, Math.Min(content.Length, 2048));
        if (DeclaresSingleByteCharset(prolog))
            return Windows1252.GetString(content);

        try
        {
            return StrictUtf8.GetString(content);
        }
        catch (DecoderFallbackException)
        {
            return Windows1252.GetString(content);
        }
    }

    private static bool DeclaresSingleByteCharset(string prolog)
    {
        var headerEnd = prolog.IndexOf('<');
        var header = headerEnd >= 0 ? prolog[..headerEnd] : prolog;

        var charset = SgmlHeaderValue(header, "CHARSET");
        if (charset is not null && IsSingleByteCharset(charset))
            return true;

        var encoding = SgmlHeaderValue(header, "ENCODING");
        if (encoding is not null && IsSingleByteCharset(encoding))
            return true;

        var xmlDeclaration = XmlEncodingPattern().Match(prolog);
        return xmlDeclaration.Success && IsSingleByteCharset(xmlDeclaration.Groups[1].Value);
    }

    private static string? SgmlHeaderValue(string header, string key)
    {
        foreach (var rawLine in header.Split('\n'))
        {
            var line = rawLine.Trim();
            var colon = line.IndexOf(':');
            if (colon > 0 && line[..colon].Trim().Equals(key, StringComparison.OrdinalIgnoreCase))
                return line[(colon + 1)..].Trim();
        }

        return null;
    }

    private static bool IsSingleByteCharset(string value)
    {
        var normalized = value.Trim().ToUpperInvariant().Replace("-", "").Replace("_", "");
        return normalized is "1252" or "WINDOWS1252" or "CP1252" or "ISO88591" or "88591" or "LATIN1";
    }

    // --- Leitura da árvore ---

    /// <summary>Nó genérico do OFX: agregado (com filhos) ou elemento (com valor).</summary>
    internal sealed class OfxNode(string name, string? value = null)
    {
        public string Name { get; } = name;
        public string? Value { get; } = value;
        public List<OfxNode> Children { get; } = [];
    }

    private static bool IsXml(string text, int ofxStart)
    {
        var prolog = text[..ofxStart];
        return prolog.Contains("<?xml", StringComparison.OrdinalIgnoreCase)
               || prolog.Contains("<?OFX", StringComparison.OrdinalIgnoreCase);
    }

    private static OfxNode? ParseXml(string text)
    {
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = MaxXmlCharacters,
            // Sem DTD não há entidades declaradas; o limite baixo é só uma segunda barreira
            MaxCharactersFromEntities = 1024,
            IgnoreComments = true,
            IgnoreProcessingInstructions = true
        };

        try
        {
            using var reader = XmlReader.Create(new StringReader(text.TrimStart()), settings);
            var document = XDocument.Load(reader);
            return document.Root is null ? null : ToNode(document.Root);
        }
        catch (XmlException)
        {
            throw new InvalidStatementFileException(InvalidFileMessage);
        }
    }

    private static OfxNode ToNode(XElement element)
    {
        var name = element.Name.LocalName.ToUpperInvariant();
        if (!element.HasElements)
            return new OfxNode(name, element.Value.Trim());

        var node = new OfxNode(name);
        foreach (var child in element.Elements())
            node.Children.Add(ToNode(child));
        return node;
    }

    /// <summary>
    /// Leitura tolerante do SGML: tag seguida de texto é um elemento (fecha sozinho; a tag de fechamento, se
    /// houver, é consumida); tag seguida de outra tag é um agregado, fechado pela sua tag de fechamento.
    /// Fechamento sem abertura correspondente é ignorado.
    /// </summary>
    internal static OfxNode? ParseSgml(string text, int start)
    {
        var stack = new List<OfxNode>();
        OfxNode? root = null;
        var i = start;

        while (i < text.Length)
        {
            var open = text.IndexOf('<', i);
            if (open < 0)
                break;

            // Comentários, instruções e declarações são ignorados
            if (Matches(text, open, "<!--"))
            {
                var endComment = text.IndexOf("-->", open + 4, StringComparison.Ordinal);
                i = endComment < 0 ? text.Length : endComment + 3;
                continue;
            }

            var close = text.IndexOf('>', open + 1);
            if (close < 0)
                break;

            var tag = text[(open + 1)..close].Trim();
            i = close + 1;

            if (tag.Length == 0 || tag[0] is '?' or '!')
                continue;

            if (tag[0] == '/')
            {
                var closingName = tag[1..].Trim().ToUpperInvariant();
                var index = stack.FindLastIndex(n => n.Name == closingName);
                if (index >= 0)
                    stack.RemoveRange(index, stack.Count - index);
                continue;
            }

            var name = tag.Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries)[0].ToUpperInvariant();
            var nextTag = text.IndexOf('<', i);
            var rawValue = nextTag < 0 ? text[i..] : text[i..nextTag];
            var value = rawValue.Trim();

            if (value.Length > 0)
            {
                // Elemento com valor
                var leaf = new OfxNode(name, DecodeEntities(value));
                if (stack.Count == 0)
                    return null;
                stack[^1].Children.Add(leaf);
                i = nextTag < 0 ? text.Length : nextTag;

                // Consome a tag de fechamento do próprio elemento, quando existir
                var closingTag = $"</{name}>";
                if (nextTag >= 0 && Matches(text, nextTag, closingTag))
                    i = nextTag + closingTag.Length;
                continue;
            }

            // Agregado
            var node = new OfxNode(name);
            if (stack.Count == 0)
            {
                if (root is not null)
                    break;
                root = node;
            }
            else
            {
                stack[^1].Children.Add(node);
            }

            stack.Add(node);
        }

        return root;
    }

    private static bool Matches(string text, int index, string value) =>
        index + value.Length <= text.Length
        && string.Compare(text, index, value, 0, value.Length, StringComparison.OrdinalIgnoreCase) == 0;

    private static string DecodeEntities(string value)
    {
        if (!value.Contains('&'))
            return value;

        return EntityPattern().Replace(value, match =>
        {
            var entity = match.Groups[1].Value;
            switch (entity.ToLowerInvariant())
            {
                case "amp": return "&";
                case "lt": return "<";
                case "gt": return ">";
                case "quot": return "\"";
                case "apos": return "'";
                case "nbsp": return " ";
            }

            if (entity.StartsWith('#'))
            {
                var isHex = entity.Length > 1 && (entity[1] == 'x' || entity[1] == 'X');
                var digits = isHex ? entity[2..] : entity[1..];
                if (int.TryParse(digits, isHex ? NumberStyles.HexNumber : NumberStyles.Integer, CultureInfo.InvariantCulture, out var code)
                    && code is > 0 and <= 0x10FFFF and not (>= 0xD800 and <= 0xDFFF))
                    return char.ConvertFromUtf32(code);
            }

            return match.Value;
        });
    }

    // --- Extração ---

    private static OfxStatement Extract(OfxNode root)
    {
        if (Descendants(root, "CREDITCARDMSGSRSV1").Any() || Descendants(root, "CCSTMTRS").Any())
            throw new InvalidStatementFileException(CreditCardStatementMessage);

        var statements = Descendants(root, "STMTRS").ToList();
        if (statements.Count == 0)
            throw new InvalidStatementFileException(NoStatementMessage);
        if (statements.Count > 1)
            throw new InvalidStatementFileException(MultipleAccountsMessage);

        var statement = statements[0];
        var account = Descendants(statement, "BANKACCTFROM").FirstOrDefault();
        var transactionList = Descendants(statement, "BANKTRANLIST").FirstOrDefault();
        var ledger = Descendants(statement, "LEDGERBAL").FirstOrDefault();
        var institution = Descendants(root, "FI").FirstOrDefault();

        var transactionNodes = transactionList is null ? [] : Descendants(transactionList, "STMTTRN").ToList();
        if (transactionNodes.Count > MaxTransactions)
            throw new InvalidStatementFileException(TooManyTransactionsMessage);

        var transactions = transactionNodes.Select(ReadTransaction).ToList();

        return new OfxStatement(
            BankName: NullIfEmpty(FindValue(institution, "ORG")),
            BankId: NullIfEmpty(FindValue(account, "BANKID")),
            BranchId: NullIfEmpty(FindValue(account, "BRANCHID")),
            AccountId: NullIfEmpty(FindValue(account, "ACCTID")),
            AccountType: NullIfEmpty(FindValue(account, "ACCTTYPE"))?.ToUpperInvariant(),
            PeriodStart: ParseDate(FindValue(transactionList, "DTSTART")),
            PeriodEnd: ParseDate(FindValue(transactionList, "DTEND")),
            LedgerBalance: ledger is null ? null : ParseAmount(FindValue(ledger, "BALAMT")),
            LedgerBalanceDate: ParseDate(FindValue(ledger, "DTASOF")),
            Transactions: transactions);
    }

    private static OfxStatementTransaction ReadTransaction(OfxNode node)
    {
        var date = ParseDate(FindValue(node, "DTPOSTED")) ?? ParseDate(FindValue(node, "DTUSER"));
        var amount = ParseAmount(FindValue(node, "TRNAMT")) ?? 0m;
        var description = BuildDescription(FindValue(node, "NAME"), FindValue(node, "MEMO"));

        return new OfxStatementTransaction(
            Date: date,
            Amount: amount,
            Description: description,
            FitId: NullIfEmpty(FindValue(node, "FITID")),
            BankType: NullIfEmpty(FindValue(node, "TRNTYPE"))?.ToUpperInvariant());
    }

    /// <summary>
    /// Descendentes com o nome informado, sem entrar nos encontrados (um agregado aninhado por engano no SGML
    /// não é contado duas vezes).
    /// </summary>
    private static IEnumerable<OfxNode> Descendants(OfxNode node, string name)
    {
        foreach (var child in node.Children)
        {
            if (child.Name == name)
            {
                yield return child;
                continue;
            }

            foreach (var match in Descendants(child, name))
                yield return match;
        }
    }

    /// <summary>
    /// Valor do primeiro elemento com o nome informado dentro do agregado, sem entrar em agregados de mesmo nome
    /// do próprio agregado (ex.: um STMTTRN aninhado em outro por falta de fechamento).
    /// </summary>
    private static string? FindValue(OfxNode? node, string name)
    {
        if (node is null)
            return null;

        var queue = new Queue<OfxNode>(node.Children);
        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (current.Name == name && current.Value is not null)
                return current.Value;
            if (current.Name == node.Name)
                continue;
            foreach (var child in current.Children)
                queue.Enqueue(child);
        }

        return null;
    }

    /// <summary>
    /// Data OFX (<c>yyyyMMdd[HHmmss[.XXX]][[±h:tz]]</c>): só o dia do calendário escrito no arquivo, à meia-noite UTC.
    /// </summary>
    internal static DateTime? ParseDate(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var trimmed = value.Trim();
        if (trimmed.Length < 8)
            return null;

        return DateTime.TryParseExact(trimmed[..8], "yyyyMMdd", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var date)
            ? DateTime.SpecifyKind(date, DateTimeKind.Utc)
            : null;
    }

    /// <summary>
    /// Valor com ponto ou vírgula decimal. Com os dois, o último é o separador decimal e o outro é de milhar.
    /// Null quando ausente ou ilegível.
    /// </summary>
    internal static decimal? ParseAmount(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var text = value.Trim().Replace(" ", "").Replace("+", "");
        var lastDot = text.LastIndexOf('.');
        var lastComma = text.LastIndexOf(',');

        if (lastDot >= 0 && lastComma >= 0)
        {
            text = lastComma > lastDot
                ? text.Replace(".", "").Replace(',', '.')
                : text.Replace(",", "");
        }
        else if (lastComma >= 0)
        {
            text = text.Replace(',', '.');
        }

        return decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture, out var amount)
            ? amount
            : null;
    }

    /// <summary>
    /// Descrição a partir de NAME e MEMO: um só quando o outro falta, é igual ou está contido nele; os dois
    /// ("NAME - MEMO") quando se complementam. Espaços repetidos removidos e corte em 500 caracteres.
    /// </summary>
    internal static string BuildDescription(string? name, string? memo)
    {
        var n = CollapseSpaces(name);
        var m = CollapseSpaces(memo);

        string description;
        if (n.Length == 0)
            description = m;
        else if (m.Length == 0)
            description = n;
        else if (m.Contains(n, StringComparison.OrdinalIgnoreCase))
            description = m;
        else if (n.Contains(m, StringComparison.OrdinalIgnoreCase))
            description = n;
        else
            description = $"{n} - {m}";

        return description.Length > MaxDescriptionLength ? description[..MaxDescriptionLength].TrimEnd() : description;
    }

    private static string CollapseSpaces(string? value) =>
        string.IsNullOrWhiteSpace(value) ? string.Empty : WhitespacePattern().Replace(value.Trim(), " ");

    private static string? NullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    [GeneratedRegex(@"<!\s*(DOCTYPE|ENTITY)", RegexOptions.IgnoreCase)]
    private static partial Regex DtdPattern();

    [GeneratedRegex(@"<\?xml[^>]*encoding\s*=\s*[""']([^""']+)[""']", RegexOptions.IgnoreCase)]
    private static partial Regex XmlEncodingPattern();

    [GeneratedRegex(@"&(#?[A-Za-z0-9]+);")]
    private static partial Regex EntityPattern();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespacePattern();
}
