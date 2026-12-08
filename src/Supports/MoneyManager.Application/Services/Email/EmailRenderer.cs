using System.Text.RegularExpressions;

namespace MoneyManager.Application.Services.Email;

/// <summary>E-mail pronto para o envio: assunto, HTML completo (com o layout fixo) e texto puro.</summary>
public sealed record RenderedEmail(string Subject, string Html, string Text);

/// <summary>
/// Monta o e-mail a partir do template e dos valores dos placeholders. A substituição é feita numa
/// única passada, então um valor que contenha <c>{{...}}</c> não é substituído de novo. No HTML os
/// valores são escapados (um nome com <c>&lt;script&gt;</c> vira texto); no texto puro e no assunto,
/// não. Placeholder sem valor vira texto vazio. Os nomes não diferenciam maiúsculas
/// (<c>{{diasSemAcesso}}</c> e <c>{{diassemacesso}}</c> são o mesmo placeholder).
/// </summary>
public static partial class EmailRenderer
{
    [GeneratedRegex(@"\{\{\s*([a-zA-Z]+)\s*\}\}")]
    private static partial Regex PlaceholderRegex();

    public static RenderedEmail Render(EmailTemplateContent template, IReadOnlyDictionary<string, string>? values)
    {
        values = ToCaseInsensitive(values);

        var subject = ReplaceLineBreaks(Replace(template.Subject, values, htmlEncode: false));
        var contentHtml = Replace(template.Html, values, htmlEncode: true);
        var contentText = Replace(template.Text, values, htmlEncode: false);

        return new RenderedEmail(
            subject,
            EmailTemplateCatalog.WrapHtml(subject, contentHtml),
            EmailTemplateCatalog.WrapText(contentText));
    }

    /// <summary>Nomes dos placeholders usados no texto, sem repetição e em minúsculas.</summary>
    public static IReadOnlyList<string> FindPlaceholders(string text)
        => PlaceholderRegex().Matches(text)
            .Select(m => m.Groups[1].Value.ToLowerInvariant())
            .Distinct()
            .ToList();

    // A fila guarda os nomes em minúsculas; o catálogo e os dados de exemplo, como no template
    private static Dictionary<string, string> ToCaseInsensitive(IReadOnlyDictionary<string, string>? values)
    {
        var lookup = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in values ?? new Dictionary<string, string>())
            lookup[name] = value;
        return lookup;
    }

    private static string Replace(string text, IReadOnlyDictionary<string, string> values, bool htmlEncode)
        => PlaceholderRegex().Replace(text, match =>
        {
            var name = match.Groups[1].Value;
            var value = values.TryGetValue(name, out var found) ? found ?? string.Empty : string.Empty;
            return htmlEncode ? EmailTemplateCatalog.HtmlEncode(value) : value;
        });

    // Assunto é cabeçalho do e-mail: quebra de linha não pode entrar
    private static string ReplaceLineBreaks(string subject)
        => subject.Replace("\r", " ").Replace("\n", " ").Trim();
}
