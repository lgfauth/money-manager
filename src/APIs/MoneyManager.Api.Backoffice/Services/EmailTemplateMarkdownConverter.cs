using Markdig;
using Markdig.Renderers;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using MoneyManager.Application.Services.Email;

namespace MoneyManager.Api.Administration.Services;

/// <summary>
/// Converte o corpo em Markdown dos templates de e-mail em HTML e em texto puro, com o Markdig (só
/// a API Backoffice usa o Markdig; a API Operacional e o Worker recebem o resultado pronto).
/// HTML escrito direto no Markdown é exibido como texto. Os placeholders <c>{{nome}}</c> são
/// preservados nos dois formatos, inclusive dentro de links.
/// </summary>
public static class EmailTemplateMarkdownConverter
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .DisableHtml()
        .Build();

    public static EmailTemplateDraft Convert(string subject, string markdown)
    {
        var source = EmailTemplateMarkdown.ProtectPlaceholders(markdown.Trim());

        var html = Markdown.ToHtml(source, Pipeline);
        var text = ToPlainText(source);

        return new EmailTemplateDraft(
            subject.Trim(),
            markdown.Trim(),
            EmailTemplateMarkdown.RestorePlaceholders(html).Trim(),
            EmailTemplateMarkdown.RestorePlaceholders(text).Trim());
    }

    /// <summary>
    /// Texto puro com uma linha em branco entre os blocos, itens de lista com hífen e o endereço de
    /// cada link entre parênteses depois do texto (no texto puro o link não é clicável).
    /// </summary>
    private static string ToPlainText(string markdown)
    {
        var document = Markdown.Parse(markdown, Pipeline);

        foreach (var link in document.Descendants<LinkInline>().ToList())
        {
            if (!link.IsImage && !link.IsAutoLink && !string.IsNullOrWhiteSpace(link.Url))
                link.InsertAfter(new LiteralInline($" ({link.Url})"));
        }

        var blocks = new List<string>();
        foreach (var block in document)
        {
            if (block is ListBlock list)
            {
                blocks.Add(string.Join('\n', list.OfType<ListItemBlock>().Select(item => "- " + RenderPlain(item))));
            }
            else if (block is ThematicBreakBlock)
            {
                blocks.Add("----");
            }
            else
            {
                var rendered = RenderPlain(block);
                if (rendered.Length > 0)
                    blocks.Add(rendered);
            }
        }

        return string.Join("\n\n", blocks);
    }

    private static string RenderPlain(MarkdownObject block)
    {
        using var writer = new StringWriter();
        var renderer = new HtmlRenderer(writer)
        {
            EnableHtmlForBlock = false,
            EnableHtmlForInline = false,
            EnableHtmlEscape = false,
        };
        Pipeline.Setup(renderer);
        renderer.Render(block);
        writer.Flush();
        return writer.ToString().Trim();
    }
}
