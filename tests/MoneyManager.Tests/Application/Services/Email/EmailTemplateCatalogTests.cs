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
        // Assert — FindPlaceholders devolve em minúsculas; os nomes não diferenciam maiúsculas
        foreach (var required in definition.RequiredPlaceholders.Select(r => r.ToLowerInvariant()))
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
        Assert.All(used, name => Assert.Contains(name, definition.AllowedPlaceholders, StringComparer.OrdinalIgnoreCase));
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
    public void InactivityReminder_ShouldRequireTheUnsubscribeLink()
    {
        // Arrange
        var definition = EmailTemplateCatalog.Get(EmailType.InactivityReminder);

        // Assert
        Assert.Equal([EmailTemplateCatalog.UnsubscribeLink], definition.RequiredPlaceholders);
        Assert.Equal(
            [EmailTemplateCatalog.Name, EmailTemplateCatalog.Link, EmailTemplateCatalog.DaysWithoutAccess, EmailTemplateCatalog.UnsubscribeLink],
            definition.AllowedPlaceholders);
    }

    [Fact]
    public void InactivityFinalNotice_ShouldRequireTheDeletionDateAndNotAllowTheUnsubscribeLink()
    {
        // Arrange — o aviso final é enviado sempre e não tem opção de desativação
        var definition = EmailTemplateCatalog.Get(EmailType.InactivityFinalNotice);

        // Assert
        Assert.Equal([EmailTemplateCatalog.DeletionDate], definition.RequiredPlaceholders);
        Assert.Equal(
            [EmailTemplateCatalog.Name, EmailTemplateCatalog.Link, EmailTemplateCatalog.DaysWithoutAccess, EmailTemplateCatalog.DeletionDate],
            definition.AllowedPlaceholders);
    }

    [Theory]
    [InlineData(EmailType.InactivityReminder, "Faz 45 dias", "email-preferences/opt-out?token=exemplo")]
    [InlineData(EmailType.InactivityFinalNotice, "Faz 60 dias", "A partir de 22/02/2027")]
    public void InactivityDefaults_WithSampleValues_ShouldRenderEveryPlaceholder(EmailType type, string days, string expected)
    {
        // Arrange — mesma montagem da pré-visualização do Backoffice
        var definition = EmailTemplateCatalog.Get(type);

        // Act
        var email = EmailRenderer.Render(definition.DefaultContent, definition.SampleValues);

        // Assert
        Assert.Contains(days, email.Html);
        Assert.Contains(days, email.Text);
        Assert.Contains(expected, email.Html);
        Assert.Contains(expected, email.Text);
        Assert.Contains("https://moneymanager.com.br/login", email.Text);
        Assert.DoesNotContain("{{", email.Html + email.Text);
    }

    [Fact]
    public void InactiveAccountDeleted_ShouldRequireTheLinkAndAllowOnlyNameAndLink()
    {
        // Arrange — a conta já não existe: sem data de exclusão, dias sem acesso nem descadastro
        var definition = EmailTemplateCatalog.Get(EmailType.InactiveAccountDeleted);

        // Assert
        Assert.Equal([EmailTemplateCatalog.Link], definition.RequiredPlaceholders);
        Assert.Equal([EmailTemplateCatalog.Name, EmailTemplateCatalog.Link], definition.AllowedPlaceholders);
        Assert.Equal("Conta excluída por inatividade", definition.DisplayName);
    }

    [Fact]
    public void InactiveAccountDeleted_WithSampleValues_ShouldRenderTheRegisterLink()
    {
        // Arrange — mesma montagem da pré-visualização do Backoffice
        var definition = EmailTemplateCatalog.Get(EmailType.InactiveAccountDeleted);

        // Act
        var email = EmailRenderer.Render(definition.DefaultContent, definition.SampleValues);

        // Assert
        Assert.Equal("Sua conta no MoneyManager foi excluída", email.Subject);
        Assert.Contains("Olá, Maria!", email.Html);
        Assert.Contains("Olá, Maria!", email.Text);
        Assert.Contains("href=\"https://moneymanager.com.br/register\"", email.Html);
        Assert.Contains("https://moneymanager.com.br/register", email.Text);
        Assert.Contains("criar uma conta nova", email.Text);
        Assert.DoesNotContain("{{", email.Subject + email.Html + email.Text);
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
    [InlineData("InactivityReminder", EmailType.InactivityReminder)]
    [InlineData("inactivityfinalnotice", EmailType.InactivityFinalNotice)]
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
