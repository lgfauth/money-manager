using MoneyManager.Application.Services.Email;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using Xunit;

namespace MoneyManager.Tests.Application.Services.Email;

public class EmailTemplateCatalogTests
{
    public static TheoryData<EmailType> AllTypes()
    {
        var data = new TheoryData<EmailType>();
        foreach (var type in Enum.GetValues<EmailType>())
            data.Add(type);
        return data;
    }

    [Fact]
    public void All_ShouldHaveOneDefinitionPerEmailType()
    {
        // Assert
        Assert.Equal(Enum.GetValues<EmailType>(), EmailTemplateCatalog.All.Select(d => d.Type));
    }

    [Theory]
    [MemberData(nameof(AllTypes))]
    public void Defaults_ShouldContainRequiredPlaceholdersInHtmlAndText(EmailType type)
    {
        // Arrange
        var definition = EmailTemplateCatalog.Get(type);

        // Assert
        foreach (var required in definition.RequiredPlaceholders)
        {
            Assert.Contains(required, EmailRenderer.FindPlaceholders(definition.DefaultHtml));
            Assert.Contains(required, EmailRenderer.FindPlaceholders(definition.DefaultText));
            Assert.Contains(required, EmailRenderer.FindPlaceholders(definition.DefaultMarkdown));
        }
    }

    [Theory]
    [MemberData(nameof(AllTypes))]
    public void Defaults_ShouldUseOnlyAllowedPlaceholders(EmailType type)
    {
        // Arrange
        var definition = EmailTemplateCatalog.Get(type);
        var used = EmailRenderer.FindPlaceholders(
            definition.DefaultSubject + definition.DefaultMarkdown + definition.DefaultHtml + definition.DefaultText);

        // Assert
        Assert.All(used, name => Assert.Contains(name, definition.AllowedPlaceholders));
        Assert.All(definition.RequiredPlaceholders, name => Assert.Contains(name, definition.AllowedPlaceholders));
        Assert.All(definition.AllowedPlaceholders, name => Assert.Contains(name, EmailTemplateCatalog.KnownPlaceholders));
    }

    [Theory]
    [MemberData(nameof(AllTypes))]
    public void SampleValues_ShouldFillEveryAllowedPlaceholder(EmailType type)
    {
        // Arrange
        var definition = EmailTemplateCatalog.Get(type);

        // Assert
        Assert.Equal(definition.AllowedPlaceholders.OrderBy(n => n), definition.SampleValues.Keys.OrderBy(n => n));
    }

    [Theory]
    [InlineData(EmailType.EmailConfirmation)]
    [InlineData(EmailType.PasswordReset)]
    public void LinkEmails_ShouldRequireTheLink(EmailType type)
    {
        // Assert
        Assert.Contains(EmailTemplateCatalog.Link, EmailTemplateCatalog.Get(type).RequiredPlaceholders);
    }

    [Fact]
    public void EmailChangedNotice_ShouldNotAllowTheLink()
    {
        // Assert — o aviso vai ao endereço antigo e não leva link com token
        Assert.DoesNotContain(EmailTemplateCatalog.Link, EmailTemplateCatalog.Get(EmailType.EmailChangedNotice).AllowedPlaceholders);
    }

    [Fact]
    public void Get_WithUnknownType_ShouldThrow()
    {
        // Act & Assert
        Assert.Throws<ArgumentOutOfRangeException>(() => EmailTemplateCatalog.Get((EmailType)999));
    }

    [Theory]
    [InlineData("EmailConfirmation", EmailType.EmailConfirmation)]
    [InlineData("passwordreset", EmailType.PasswordReset)]
    [InlineData(" PasswordChanged ", EmailType.PasswordChanged)]
    [InlineData("EMAILCHANGEDNOTICE", EmailType.EmailChangedNotice)]
    public void TryParseType_WithTypeName_ShouldReturnTheType(string value, EmailType expected)
    {
        // Act
        var parsed = EmailTemplateCatalog.TryParseType(value, out var type);

        // Assert
        Assert.True(parsed);
        Assert.Equal(expected, type);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("1")]
    [InlineData("999")]
    [InlineData("EmailConfirmation,PasswordReset")]
    [InlineData("Test")]
    public void TryParseType_WithNumberCombinationOrUnknownName_ShouldFail(string? value)
    {
        // Act
        var parsed = EmailTemplateCatalog.TryParseType(value, out _);

        // Assert
        Assert.False(parsed);
    }

    [Fact]
    public void ContentOrDefault_WithoutStoredTemplate_ShouldUseTheDefault()
    {
        // Act
        var content = EmailTemplateCatalog.ContentOrDefault(EmailType.PasswordReset, null);

        // Assert
        Assert.Equal(EmailTemplateCatalog.Get(EmailType.PasswordReset).DefaultContent, content);
    }

    [Fact]
    public void ContentOrDefault_WithStoredTemplate_ShouldUseTheStoredSubjectHtmlAndText()
    {
        // Arrange
        var stored = new EmailTemplate
        {
            Type = EmailType.PasswordReset,
            Subject = "Novo assunto",
            Markdown = "Novo corpo {{link}}",
            Html = "<p>Novo corpo {{link}}</p>",
            Text = "Novo corpo {{link}}",
        };

        // Act
        var content = EmailTemplateCatalog.ContentOrDefault(EmailType.PasswordReset, stored);

        // Assert
        Assert.Equal(new EmailTemplateContent("Novo assunto", "<p>Novo corpo {{link}}</p>", "Novo corpo {{link}}"), content);
    }

    [Theory]
    [InlineData("", "<p>x</p>", "x")]
    [InlineData("Assunto", " ", "x")]
    [InlineData("Assunto", "<p>x</p>", "")]
    public void ContentOrDefault_WithIncompleteStoredTemplate_ShouldUseTheDefault(string subject, string html, string text)
    {
        // Arrange
        var stored = new EmailTemplate { Type = EmailType.PasswordChanged, Subject = subject, Html = html, Text = text };

        // Act
        var content = EmailTemplateCatalog.ContentOrDefault(EmailType.PasswordChanged, stored);

        // Assert
        Assert.Equal(EmailTemplateCatalog.Get(EmailType.PasswordChanged).DefaultContent, content);
    }

    [Theory]
    [MemberData(nameof(AllTypes))]
    public void CreateDefaultTemplate_ShouldCopyTheDefaultsAsSystem(EmailType type)
    {
        // Arrange
        var now = new DateTime(2026, 12, 7, 15, 0, 0, DateTimeKind.Utc);
        var definition = EmailTemplateCatalog.Get(type);

        // Act
        var template = EmailTemplateCatalog.CreateDefaultTemplate(type, now);

        // Assert
        Assert.Equal(type, template.Type);
        Assert.Equal(definition.DefaultSubject, template.Subject);
        Assert.Equal(definition.DefaultMarkdown, template.Markdown);
        Assert.Equal(definition.DefaultHtml, template.Html);
        Assert.Equal(definition.DefaultText, template.Text);
        Assert.Equal(now, template.UpdatedAt);
        Assert.Equal(EmailTemplate.SystemUser, template.UpdatedBy);
    }
}
