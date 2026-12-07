using Microsoft.Extensions.Logging.Abstractions;
using MoneyManager.Application.Services;
using MoneyManager.Application.Services.Email;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Interfaces;
using NSubstitute;
using Xunit;

namespace MoneyManager.Tests.Application.Services;

public class EmailTemplateAdminServiceTests
{
    private static readonly DateTime Now = new(2026, 12, 7, 15, 0, 0, DateTimeKind.Utc);

    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly IEmailTemplateRepository _templates = Substitute.For<IEmailTemplateRepository>();
    private readonly IEmailOutboxService _outboxService = Substitute.For<IEmailOutboxService>();
    private readonly EmailTemplateAdminService _service;

    public EmailTemplateAdminServiceTests()
    {
        _unitOfWork.EmailTemplates.Returns(_templates);
        _templates.GetAllAsync().Returns(new List<EmailTemplate>());
        _templates.GetAsync(Arg.Any<EmailType>()).Returns((EmailTemplate?)null);
        _service = new EmailTemplateAdminService(
            _unitOfWork,
            _outboxService,
            new FixedTimeProvider(new DateTimeOffset(Now)),
            NullLogger<EmailTemplateAdminService>.Instance);
    }

    private static EmailTemplate Edited(EmailType type) => new()
    {
        Type = type,
        Subject = "Assunto editado",
        Markdown = "Corpo editado {{link}}",
        Html = "<p>Corpo editado {{link}}</p>",
        Text = "Corpo editado {{link}}",
        UpdatedAt = Now.AddDays(-1),
        UpdatedBy = "ana",
    };

    [Fact]
    public async Task GetAllAsync_WithoutStoredTemplates_ShouldListEveryTypeWithTheDefaults()
    {
        // Act
        var templates = await _service.GetAllAsync();

        // Assert
        Assert.Equal(Enum.GetValues<EmailType>(), templates.Select(t => t.Type));
        Assert.All(templates, t =>
        {
            var definition = EmailTemplateCatalog.Get(t.Type);
            Assert.Equal(definition.DisplayName, t.DisplayName);
            Assert.Equal(definition.DefaultSubject, t.Subject);
            Assert.True(t.IsDefault);
            Assert.Null(t.UpdatedBy);
            Assert.Null(t.UpdatedAt);
            Assert.Equal(definition.AllowedPlaceholders, t.AllowedPlaceholders);
            Assert.Equal(definition.RequiredPlaceholders, t.RequiredPlaceholders);
        });
    }

    [Fact]
    public async Task GetAllAsync_WithStoredTemplates_ShouldUseThemAndMarkOnlyTheSystemOnesAsDefault()
    {
        // Arrange
        _templates.GetAllAsync().Returns(new List<EmailTemplate>
        {
            Edited(EmailType.PasswordReset),
            EmailTemplateCatalog.CreateDefaultTemplate(EmailType.EmailConfirmation, Now),
        });

        // Act
        var templates = (await _service.GetAllAsync()).ToDictionary(t => t.Type);

        // Assert
        Assert.Equal("Assunto editado", templates[EmailType.PasswordReset].Subject);
        Assert.False(templates[EmailType.PasswordReset].IsDefault);
        Assert.Equal("ana", templates[EmailType.PasswordReset].UpdatedBy);
        Assert.True(templates[EmailType.EmailConfirmation].IsDefault);
        Assert.Equal(EmailTemplate.SystemUser, templates[EmailType.EmailConfirmation].UpdatedBy);
        Assert.Equal(Now, templates[EmailType.EmailConfirmation].UpdatedAt);
    }

    [Fact]
    public async Task GetAsync_WithoutStoredTemplate_ShouldReturnTheDefaultMarkdown()
    {
        // Act
        var template = await _service.GetAsync(EmailType.PasswordChanged);

        // Assert
        Assert.Equal(EmailTemplateCatalog.Get(EmailType.PasswordChanged).DefaultMarkdown, template.Markdown);
        Assert.True(template.IsDefault);
    }

    [Fact]
    public async Task GetAsync_WithStoredTemplate_ShouldReturnTheStoredMarkdown()
    {
        // Arrange
        _templates.GetAsync(EmailType.PasswordReset).Returns(Edited(EmailType.PasswordReset));

        // Act
        var template = await _service.GetAsync(EmailType.PasswordReset);

        // Assert
        Assert.Equal("Corpo editado {{link}}", template.Markdown);
        Assert.False(template.IsDefault);
    }

    [Fact]
    public async Task UpdateAsync_ShouldSaveTheConvertedTemplateWithOperatorAndDate()
    {
        // Arrange
        EmailTemplate? saved = null;
        await _templates.SaveAsync(Arg.Do<EmailTemplate>(t => saved = t));
        var draft = new EmailTemplateDraft("  Novo assunto  ", " Corpo {{link}} \n", "<p>Corpo {{link}}</p>", "Corpo {{link}}");

        // Act
        var result = await _service.UpdateAsync(EmailType.PasswordReset, draft, " ana ");

        // Assert
        Assert.NotNull(saved);
        Assert.Equal(EmailType.PasswordReset, saved!.Type);
        Assert.Equal("Novo assunto", saved.Subject);
        Assert.Equal("Corpo {{link}}", saved.Markdown);
        Assert.Equal("<p>Corpo {{link}}</p>", saved.Html);
        Assert.Equal("Corpo {{link}}", saved.Text);
        Assert.Equal(Now, saved.UpdatedAt);
        Assert.Equal("ana", saved.UpdatedBy);
        Assert.Equal("Novo assunto", result.Subject);
        Assert.Equal("Corpo {{link}}", result.Markdown);
        Assert.False(result.IsDefault);
    }

    [Fact]
    public async Task UpdateAsync_WithoutOperator_ShouldSaveAsUnknown()
    {
        // Arrange
        EmailTemplate? saved = null;
        await _templates.SaveAsync(Arg.Do<EmailTemplate>(t => saved = t));

        // Act
        await _service.UpdateAsync(EmailType.PasswordChanged, new EmailTemplateDraft("A", "B", "<p>B</p>", "B"), " ");

        // Assert
        Assert.Equal("unknown", saved!.UpdatedBy);
    }

    [Fact]
    public void Preview_ShouldRenderWithSampleValuesAndTheFixedLayout()
    {
        // Arrange
        var draft = new EmailTemplateDraft(
            "Oi {{nome}}",
            "Oi {{nome}}, [confirme]({{link}}) em {{validade}}.",
            "<p>Oi {{nome}}, <a href=\"{{link}}\">confirme</a> em {{validade}}.</p>",
            "Oi {{nome}}, confirme ({{link}}) em {{validade}}.");

        // Act
        var preview = _service.Preview(EmailType.EmailConfirmation, draft);

        // Assert
        Assert.Equal("Oi Maria", preview.Subject);
        Assert.Contains("<a href=\"https://moneymanager.com.br/confirm-email?token=exemplo\">confirme</a> em 7 dias.", preview.Html);
        Assert.Contains(EmailTemplateCatalog.BrandName, preview.Html);
        Assert.Contains(EmailTemplateCatalog.FooterText, preview.Html);
        Assert.StartsWith("<!DOCTYPE html>", preview.Html);
        Assert.Contains("Oi Maria, confirme (https://moneymanager.com.br/confirm-email?token=exemplo) em 7 dias.", preview.Text);
        Assert.EndsWith(EmailTemplateCatalog.FooterText + "\n", preview.Text);
    }

    [Fact]
    public void Preview_WithHtmlInTheGeneratedBody_ShouldKeepSampleValuesEscaped()
    {
        // Arrange — o HTML gerado vem do conversor (que já escapa o HTML digitado); os valores são escapados na substituição
        var draft = new EmailTemplateDraft("Assunto", "{{email}}", "<p>{{email}}</p>", "{{email}}");

        // Act
        var preview = _service.Preview(EmailType.PasswordChanged, draft);

        // Assert
        Assert.Contains("<p>maria@exemplo.com</p>", preview.Html);
    }

    [Fact]
    public async Task SendTestAsync_ShouldEnqueueWithoutUserWithTheSampleValues()
    {
        // Arrange
        var item = new EmailOutboxItem { Type = EmailType.PasswordReset };
        _outboxService
            .EnqueueAsync(Arg.Any<EmailType>(), Arg.Any<string?>(), Arg.Any<string>(), Arg.Any<IReadOnlyDictionary<string, string>>())
            .Returns(item);

        // Act
        var result = await _service.SendTestAsync(EmailType.PasswordReset, "teste@exemplo.com", "ana");

        // Assert
        Assert.Equal(item.Id, result.OutboxItemId);
        await _outboxService.Received(1).EnqueueAsync(
            EmailType.PasswordReset,
            null,
            "teste@exemplo.com",
            EmailTemplateCatalog.Get(EmailType.PasswordReset).SampleValues);
    }

    [Fact]
    public async Task EnsureDefaultsAsync_WithEmptyCollection_ShouldCreateOneDefaultPerType()
    {
        // Arrange
        var added = new List<EmailTemplate>();
        _templates.AddIfMissingAsync(Arg.Do<EmailTemplate>(added.Add)).Returns(true);

        // Act
        var created = await _service.EnsureDefaultsAsync();

        // Assert
        Assert.Equal(Enum.GetValues<EmailType>().Length, created);
        Assert.Equal(Enum.GetValues<EmailType>(), added.Select(t => t.Type));
        Assert.All(added, t =>
        {
            Assert.Equal(EmailTemplateCatalog.Get(t.Type).DefaultHtml, t.Html);
            Assert.Equal(EmailTemplate.SystemUser, t.UpdatedBy);
            Assert.Equal(Now, t.UpdatedAt);
        });
        await _templates.DidNotReceive().SaveAsync(Arg.Any<EmailTemplate>());
    }

    [Fact]
    public async Task EnsureDefaultsAsync_WithExistingTemplates_ShouldCountOnlyTheCreatedOnes()
    {
        // Arrange — o repositório só cria o que falta; existente devolve false e não é tocado
        _templates.AddIfMissingAsync(Arg.Is<EmailTemplate>(t => t.Type == EmailType.PasswordReset)).Returns(true);
        _templates.AddIfMissingAsync(Arg.Is<EmailTemplate>(t => t.Type != EmailType.PasswordReset)).Returns(false);

        // Act
        var created = await _service.EnsureDefaultsAsync();

        // Assert
        Assert.Equal(1, created);
        await _templates.DidNotReceive().SaveAsync(Arg.Any<EmailTemplate>());
    }
}
