using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using MoneyManager.Application.Services;

namespace MoneyManager.Infrastructure.Services.Statements;

/// <summary>Motivo pelo qual o arquivo não pôde ser lido como OFX; cada leitor traduz para a sua mensagem.</summary>
internal enum OfxParseFailure
{
    Invalid,
    TooLarge,
    Dtd
}

/// <summary>Nó genérico do OFX: agregado (com filhos) ou elemento (com valor).</summary>
internal sealed class OfxNode(string name, string? value = null)
{
    public string Name { get; } = name;
    public string? Value { get; } = value;
    public List<OfxNode> Children { get; } = [];
}

/// <summary>
/// Leitura genérica de OFX, todo em memória e sem pacote externo, comum aos leitores de extrato de conta e de
/// fatura de cartão. Aceita OFX 1.x (SGML, cabeçalho <c>OFXHEADER:100</c>, elementos sem tag de fechamento) e
/// OFX 2.x (XML). O formato é decidido pelo conteúdo, nunca pela extensão ou pelo MIME. A variante XML é lida
/// sem DTD e sem resolver entidades externas; qualquer declaração de DTD ou entidade recusa o arquivo.
/// </summary>
internal static partial class OfxParser
{
    public const long MaxBytes = 5L * 1024 * 1024;
    public const int MaxTransactions = 5_000;
    public const int MaxDescriptionLength = 500;
    private const long MaxXmlCharacters = 20L * 1024 * 1024;

    private static readonly Encoding StrictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private static readonly Encoding Windows1252;

    static OfxParser()
    {
        // Windows-1252 é o CHARSET mais comum nos OFX de bancos brasileiros; o provedor faz parte do runtime
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        Windows1252 = Encoding.GetEncoding(1252);
    }

    /// <summary>
    /// Raiz <c>OFX</c> do arquivo. Arquivo vazio, acima de 5 MB, com DTD/entidade, sem <c>&lt;OFX&gt;</c> ou
    /// malformado é recusado com a exceção criada por <paramref name="fail"/>.
    /// </summary>
    public static OfxNode Parse(byte[] content, Func<OfxParseFailure, Exception> fail)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (content.Length == 0)
            throw fail(OfxParseFailure.Invalid);
        if (content.Length > MaxBytes)
            throw fail(OfxParseFailure.TooLarge);

        var text = Decode(content);

        if (DtdPattern().IsMatch(text))
            throw fail(OfxParseFailure.Dtd);

        var ofxStart = text.IndexOf("<OFX>", StringComparison.OrdinalIgnoreCase);
        if (ofxStart < 0)
            throw fail(OfxParseFailure.Invalid);

        OfxNode? root;
        if (IsXml(text, ofxStart))
        {
            try
            {
                root = ParseXml(text);
            }
            catch (XmlException)
            {
                throw fail(OfxParseFailure.Invalid);
            }
        }
        else
        {
            root = ParseSgml(text, ofxStart);
        }

        if (root is null || !root.Name.Equals("OFX", StringComparison.Ordinal))
            throw fail(OfxParseFailure.Invalid);

        return root;
    }

    // --- Codificação ---

    /// <summary>
    /// Texto do arquivo: BOM manda; sem BOM, conteúdo que é UTF-8 válido é lido como UTF-8, qualquer que seja a
    /// declaração (CHARSET/ENCODING do cabeçalho SGML ou <c>encoding</c> do XML) — bancos como o Nubank declaram
    /// <c>CHARSET:1252</c> e gravam em UTF-8. Conteúdo que não é UTF-8 válido é lido como Windows-1252, a
    /// codificação dos OFX de bancos brasileiros que declaram 1252/ISO-8859-1. Texto só ASCII é idêntico nas duas.
    /// </summary>
    public static string Decode(byte[] content)
    {
        if (content.Length >= 3 && content[0] == 0xEF && content[1] == 0xBB && content[2] == 0xBF)
            return Encoding.UTF8.GetString(content, 3, content.Length - 3);
        if (content.Length >= 2 && ((content[0] == 0xFF && content[1] == 0xFE) || (content[0] == 0xFE && content[1] == 0xFF)))
        {
            using var reader = new StreamReader(new MemoryStream(content, writable: false), detectEncodingFromByteOrderMarks: true);
            return reader.ReadToEnd();
        }

        // Texto real em Windows-1252 com acentos quase nunca forma sequências UTF-8 válidas
        try
        {
            return StrictUtf8.GetString(content);
        }
        catch (DecoderFallbackException)
        {
            return Windows1252.GetString(content);
        }
    }

    // --- Leitura da árvore ---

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

        using var reader = XmlReader.Create(new StringReader(text.TrimStart()), settings);
        var document = XDocument.Load(reader);
        return document.Root is null ? null : ToNode(document.Root);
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
    public static OfxNode? ParseSgml(string text, int start)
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

    // --- Navegação e valores ---

    /// <summary>
    /// Descendentes com o nome informado, sem entrar nos encontrados (um agregado aninhado por engano no SGML
    /// não é contado duas vezes).
    /// </summary>
    public static IEnumerable<OfxNode> Descendants(OfxNode node, string name)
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
    public static string? FindValue(OfxNode? node, string name)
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
    /// Lançamento de um <c>STMTTRN</c>: data de <c>DTPOSTED</c> (ou <c>DTUSER</c>), valor com o sinal do arquivo
    /// (zero quando ausente ou ilegível), descrição de <c>NAME</c>/<c>MEMO</c>, <c>FITID</c> e <c>TRNTYPE</c>.
    /// </summary>
    public static OfxStatementTransaction ReadTransaction(OfxNode node)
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
    /// Data OFX (<c>yyyyMMdd[HHmmss[.XXX]][[±h:tz]]</c>): só o dia do calendário escrito no arquivo, à meia-noite UTC.
    /// </summary>
    public static DateTime? ParseDate(string? value)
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
    public static decimal? ParseAmount(string? value)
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
    public static string BuildDescription(string? name, string? memo)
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

    public static string? NullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string CollapseSpaces(string? value) =>
        string.IsNullOrWhiteSpace(value) ? string.Empty : WhitespacePattern().Replace(value.Trim(), " ");

    [GeneratedRegex(@"<!\s*(DOCTYPE|ENTITY)", RegexOptions.IgnoreCase)]
    private static partial Regex DtdPattern();

    [GeneratedRegex(@"&(#?[A-Za-z0-9]+);")]
    private static partial Regex EntityPattern();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespacePattern();
}
