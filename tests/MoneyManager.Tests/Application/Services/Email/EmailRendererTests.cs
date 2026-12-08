using MoneyManager.Application.Services.Email;
using Xunit;

namespace MoneyManager.Tests.Application.Services.Email;

public class EmailRendererTests
{
    private static readonly EmailTemplateContent Template = new(
        "Olá, {{nome}}",
        "<p>Olá, {{nome}}! <a href=\"{{link}}\">Abrir</a></p>",
        "Olá, {{nome}}! {{link}}");

    [Fact]
    public void Render_ShouldReplacePlaceholdersInSubjectHtmlAndText()
    {
        // Arrange
        var values = new Dictionary<string, string> { ["nome"] = "Maria", ["link"] = "https://exemplo.com/x?token=abc" };

        // Act
        var email = EmailRenderer.Render(Template, values);

        // Assert
        Assert.Equal("Olá, Maria", email.Subject);
        Assert.Contains("<p>Olá, Maria! <a href=\"https://exemplo.com/x?token=abc\">Abrir</a></p>", email.Html);
        Assert.Contains("Olá, Maria! https://exemplo.com/x?token=abc", email.Text);
    }

    [Fact]
    public void Render_WithScriptInName_ShouldEscapeOnlyInHtml()
    {
        // Arrange
        var values = new Dictionary<string, string> { ["nome"] = "<script>alert(1)</script>" };

        // Act
        var email = EmailRenderer.Render(Template, values);

        // Assert — no HTML o nome vira texto; no texto puro ele segue literal
        Assert.DoesNotContain("<script>", email.Html);
        Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt;", email.Html);
        Assert.Contains("<script>alert(1)</script>", email.Text);
    }

    [Fact]
    public void Render_WithQuoteInLink_ShouldNotBreakTheHrefAttribute()
    {
        // Arrange
        var values = new Dictionary<string, string> { ["link"] = "https://exemplo.com/\" onclick=\"x" };

        // Act
        var email = EmailRenderer.Render(Template, values);

        // Assert
        Assert.Contains("href=\"https://exemplo.com/&quot; onclick=&quot;x\"", email.Html);
    }

    [Fact]
    public void Render_WithMissingValue_ShouldReplaceWithEmptyText()
    {
        // Act
        var email = EmailRenderer.Render(Template, new Dictionary<string, string> { ["nome"] = "Maria" });

        // Assert
        Assert.Contains("<a href=\"\">Abrir</a>", email.Html);
        Assert.DoesNotContain("{{", email.Html);
        Assert.DoesNotContain("{{", email.Text);
    }

    [Fact]
    public void Render_WithNullValues_ShouldStillRenderLayout()
    {
        // Act
        var email = EmailRenderer.Render(Template, null);

        // Assert
        Assert.Equal("Olá,", email.Subject);
        Assert.Contains(EmailTemplateCatalog.FooterText, email.Text);
    }

    [Fact]
    public void Render_WithValueContainingPlaceholder_ShouldNotReplaceItAgain()
    {
        // Arrange
        var values = new Dictionary<string, string> { ["nome"] = "{{link}}", ["link"] = "segredo" };

        // Act
        var email = EmailRenderer.Render(Template, values);

        // Assert — uma passada só: o nome continua literal
        Assert.Contains("Olá, {{link}}! segredo", email.Text);
    }

    [Fact]
    public void Render_WithLineBreakInSubjectValue_ShouldKeepSubjectInOneLine()
    {
        // Act
        var email = EmailRenderer.Render(Template, new Dictionary<string, string> { ["nome"] = "Maria\r\nBcc: x@y.com" });

        // Assert
        Assert.DoesNotContain("\n", email.Subject);
        Assert.DoesNotContain("\r", email.Subject);
    }

    [Fact]
    public void Render_ShouldWrapContentWithFixedHeaderAndFooter()
    {
        // Act
        var email = EmailRenderer.Render(Template, new Dictionary<string, string> { ["nome"] = "Maria" });

        // Assert
        Assert.StartsWith("<!DOCTYPE html>", email.Html);
        Assert.Contains(EmailTemplateCatalog.BrandName, email.Html);
        Assert.Contains(EmailTemplateCatalog.FooterText, email.Html);
        Assert.Contains("<title>Olá, Maria</title>", email.Html);
        Assert.StartsWith(EmailTemplateCatalog.BrandName, email.Text);
        Assert.EndsWith(EmailTemplateCatalog.FooterText + "\n", email.Text);
    }

    [Fact]
    public void Render_ShouldAcceptPlaceholdersWithSpacesAndUppercase()
    {
        // Act
        var email = EmailRenderer.Render(new EmailTemplateContent("{{ Nome }}", "x", "x"), new Dictionary<string, string> { ["nome"] = "Maria" });

        // Assert
        Assert.Equal("Maria", email.Subject);
    }

    [Fact]
    public void FindPlaceholders_ShouldReturnDistinctLowercaseNames()
    {
        // Act
        var names = EmailRenderer.FindPlaceholders("{{nome}} {{ LINK }} {{nome}} {{desconhecido}} {nome}");

        // Assert
        Assert.Equal(["nome", "link", "desconhecido"], names);
    }

    [Theory]
    [InlineData("diassemacesso")]
    [InlineData("diasSemAcesso")]
    [InlineData("DIASSEMACESSO")]
    public void Render_WithCamelCasePlaceholder_ShouldFindTheValueRegardlessOfCase(string valueName)
    {
        // Arrange — a fila guarda em minúsculas; o catálogo e os exemplos, como no template
        var template = new EmailTemplateContent("{{diasSemAcesso}} dias", "<p>{{diasSemAcesso}}</p>", "{{diassemacesso}}");

        // Act
        var email = EmailRenderer.Render(template, new Dictionary<string, string> { [valueName] = "45" });

        // Assert
        Assert.Equal("45 dias", email.Subject);
        Assert.Contains("<p>45</p>", email.Html);
        Assert.Contains("45", email.Text);
    }
}
