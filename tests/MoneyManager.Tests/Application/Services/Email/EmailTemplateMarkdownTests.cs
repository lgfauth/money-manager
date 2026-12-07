using MoneyManager.Application.Services.Email;
using Xunit;

namespace MoneyManager.Tests.Application.Services.Email;

public class EmailTemplateMarkdownTests
{
    [Fact]
    public void ProtectPlaceholders_ShouldRemoveAllBracesFromPlaceholders()
    {
        // Act
        var protectedText = EmailTemplateMarkdown.ProtectPlaceholders("Olá, {{nome}}! [Confirmar]({{link}})");

        // Assert — sem chaves, o conversor de Markdown não codifica nada dentro do link
        Assert.DoesNotContain("{", protectedText);
        Assert.DoesNotContain("}", protectedText);
        Assert.Contains("[Confirmar](", protectedText);
    }

    [Fact]
    public void RestorePlaceholders_AfterProtect_ShouldReturnTheOriginalText()
    {
        // Arrange
        const string markdown = "Olá, {{nome}}! [Confirmar]({{link}}) vale por {{validade}}.";

        // Act
        var restored = EmailTemplateMarkdown.RestorePlaceholders(EmailTemplateMarkdown.ProtectPlaceholders(markdown));

        // Assert
        Assert.Equal(markdown, restored);
    }

    [Fact]
    public void RestorePlaceholders_WithSpacesAndUppercase_ShouldNormalizeToLowercaseWithoutSpaces()
    {
        // Act
        var restored = EmailTemplateMarkdown.RestorePlaceholders(EmailTemplateMarkdown.ProtectPlaceholders("{{ Nome }} e {{LINK}}"));

        // Assert
        Assert.Equal("{{nome}} e {{link}}", restored);
    }

    [Fact]
    public void ProtectPlaceholders_WithInvalidName_ShouldKeepItUntouched()
    {
        // Act — nome inválido é recusado pelo validador; aqui só não pode ser transformado
        var protectedText = EmailTemplateMarkdown.ProtectPlaceholders("{{nome_completo}}");

        // Assert
        Assert.Equal("{{nome_completo}}", protectedText);
    }

    [Fact]
    public void Draft_Content_ShouldCarrySubjectHtmlAndText()
    {
        // Arrange
        var draft = new EmailTemplateDraft("Assunto", "Corpo", "<p>Corpo</p>", "Corpo");

        // Act
        var content = draft.Content;

        // Assert
        Assert.Equal(new EmailTemplateContent("Assunto", "<p>Corpo</p>", "Corpo"), content);
    }
}
