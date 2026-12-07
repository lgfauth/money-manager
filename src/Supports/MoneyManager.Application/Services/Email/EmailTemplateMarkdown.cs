using System.Text.RegularExpressions;

namespace MoneyManager.Application.Services.Email;

/// <summary>
/// Template editado no Backoffice, já convertido: assunto, corpo em Markdown e o HTML e o texto puro
/// gerados a partir dele (sem o cabeçalho e o rodapé fixos), com os placeholders preservados.
/// </summary>
public sealed record EmailTemplateDraft(string Subject, string Markdown, string Html, string Text)
{
    public EmailTemplateContent Content => new(Subject, Html, Text);
}

/// <summary>
/// Apoio à conversão do Markdown dos templates, feita na API Backoffice. O conversor de Markdown
/// codifica <c>{</c> e <c>}</c> em URLs (<c>[link]({{link}})</c> viraria <c>%7B%7Blink%7D%7D</c>),
/// então os placeholders são trocados por marcadores só com letras antes da conversão e
/// devolvidos depois, no HTML e no texto.
/// </summary>
public static partial class EmailTemplateMarkdown
{
    private const string MarkerStart = "MMPLACEHOLDERSTART";
    private const string MarkerEnd = "MMPLACEHOLDEREND";

    [GeneratedRegex(@"\{\{\s*([a-zA-Z]+)\s*\}\}")]
    private static partial Regex PlaceholderRegex();

    [GeneratedRegex(MarkerStart + "([a-z]+)" + MarkerEnd)]
    private static partial Regex MarkerRegex();

    /// <summary>Troca cada <c>{{nome}}</c> por um marcador que o conversor de Markdown não altera.</summary>
    public static string ProtectPlaceholders(string markdown)
        => PlaceholderRegex().Replace(
            markdown,
            match => MarkerStart + match.Groups[1].Value.ToLowerInvariant() + MarkerEnd);

    /// <summary>Devolve os marcadores de <see cref="ProtectPlaceholders"/> ao formato <c>{{nome}}</c>.</summary>
    public static string RestorePlaceholders(string converted)
        => MarkerRegex().Replace(converted, match => "{{" + match.Groups[1].Value + "}}");
}
