using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.Services.Email;
using MoneyManager.Application.Validators;
using MoneyManager.Domain.Enums;
using Xunit;

namespace MoneyManager.Tests.Application.Validators;

public class EmailTemplateUpdateValidatorTests
{
    private readonly EmailTemplateUpdateValidator _validator = new();

    public static TheoryData<EmailType> AllTypes()
    {
        var data = new TheoryData<EmailType>();
        foreach (var type in Enum.GetValues<EmailType>())
            data.Add(type);
        return data;
    }

    private static EmailTemplateUpdateRequestDto Request(
        EmailType type = EmailType.EmailConfirmation,
        string subject = "Confirme seu e-mail, {{nome}}",
        string markdown = "Olá, {{nome}}! [Confirmar]({{link}}) em até {{validade}}.")
        => new() { Type = type, Subject = subject, Markdown = markdown };

    [Theory]
    [MemberData(nameof(AllTypes))]
    public void Validate_WithDefaultTemplate_ShouldPass(EmailType type)
    {
        // Arrange
        var definition = EmailTemplateCatalog.Get(type);

        // Act
        var result = _validator.Validate(Request(type, definition.DefaultSubject, definition.DefaultMarkdown));

        // Assert
        Assert.True(result.IsValid, string.Join(" | ", result.Errors.Select(e => e.ErrorMessage)));
    }

    [Fact]
    public void Validate_WithPlaceholdersInUppercaseAndWithSpaces_ShouldPass()
    {
        // Act
        var result = _validator.Validate(Request(markdown: "Olá, {{ Nome }}! Abra {{LINK}}."));

        // Assert
        Assert.True(result.IsValid);
    }

    [Fact]
    public void Validate_WithUnknownPlaceholderInBody_ShouldFailNamingItAndTheAllowedOnes()
    {
        // Act
        var result = _validator.Validate(Request(markdown: "Seu código é {{codigo}}. {{link}}"));

        // Assert
        var error = Assert.Single(result.Errors);
        Assert.Equal(nameof(EmailTemplateUpdateRequestDto.Markdown), error.PropertyName);
        Assert.Equal(
            "O placeholder {{codigo}} não pode ser usado no conteúdo deste e-mail. Use apenas: {{nome}}, {{link}}, {{validade}}, {{email}}.",
            error.ErrorMessage);
    }

    [Fact]
    public void Validate_WithUnknownPlaceholderInSubject_ShouldFail()
    {
        // Act
        var result = _validator.Validate(Request(subject: "Olá {{apelido}}"));

        // Assert
        var error = Assert.Single(result.Errors);
        Assert.Equal(nameof(EmailTemplateUpdateRequestDto.Subject), error.PropertyName);
        Assert.Contains("{{apelido}}", error.ErrorMessage);
        Assert.Contains("assunto", error.ErrorMessage);
    }

    [Fact]
    public void Validate_WithPlaceholderWithInvalidName_ShouldFail()
    {
        // Act
        var result = _validator.Validate(Request(markdown: "Olá {{nome_completo}}! {{link}}"));

        // Assert
        Assert.Contains(result.Errors, e => e.ErrorMessage.Contains("{{nome_completo}}"));
    }

    [Fact]
    public void Validate_WithPlaceholderNotAllowedForTheType_ShouldFail()
    {
        // Act — o aviso de troca de e-mail não leva link
        var result = _validator.Validate(Request(EmailType.EmailChangedNotice, "Aviso", "Olá {{nome}}, veja {{link}}"));

        // Assert
        var error = Assert.Single(result.Errors);
        Assert.Contains("{{link}}", error.ErrorMessage);
        Assert.Contains("Use apenas: {{nome}}, {{email}}.", error.ErrorMessage);
    }

    [Fact]
    public void Validate_WithoutRequiredPlaceholderInBody_ShouldFail()
    {
        // Act
        var result = _validator.Validate(Request(markdown: "Olá, {{nome}}! Confirme seu e-mail."));

        // Assert
        var error = Assert.Single(result.Errors);
        Assert.Equal(nameof(EmailTemplateUpdateRequestDto.Markdown), error.PropertyName);
        Assert.Equal("O conteúdo precisa ter o placeholder {{link}}.", error.ErrorMessage);
    }

    [Theory]
    [InlineData(EmailType.InactivityReminder, "Olá, {{nome}}! Faz {{diasSemAcesso}} dias. [Entrar]({{link}})", "{{linkDescadastro}}")]
    [InlineData(EmailType.InactivityFinalNotice, "Olá, {{nome}}! Faz {{diasSemAcesso}} dias. [Entrar]({{link}})", "{{dataExclusao}}")]
    [InlineData(EmailType.InactiveAccountDeleted, "Olá, {{nome}}! Sua conta foi excluída.", "{{link}}")]
    public void Validate_InactivityEmailWithoutItsRequiredPlaceholder_ShouldFail(EmailType type, string markdown, string expected)
    {
        // Act
        var result = _validator.Validate(Request(type, "Sentimos sua falta", markdown));

        // Assert
        var error = Assert.Single(result.Errors);
        Assert.Equal($"O conteúdo precisa ter o placeholder {expected}.", error.ErrorMessage);
    }

    [Theory]
    [InlineData(EmailType.InactivityReminder, "[Desativar]({{linkDescadastro}})")]
    [InlineData(EmailType.InactivityReminder, "[Desativar]({{linkdescadastro}})")]
    [InlineData(EmailType.InactivityReminder, "[Desativar]({{ LINKDESCADASTRO }})")]
    [InlineData(EmailType.InactivityFinalNotice, "A partir de {{dataExclusao}}.")]
    [InlineData(EmailType.InactivityFinalNotice, "A partir de {{dataexclusao}}.")]
    public void Validate_InactivityEmailWithRequiredPlaceholderInAnyCase_ShouldPass(EmailType type, string markdown)
    {
        // Act
        var result = _validator.Validate(Request(type, "Assunto", markdown));

        // Assert
        Assert.True(result.IsValid, string.Join(" | ", result.Errors.Select(e => e.ErrorMessage)));
    }

    [Fact]
    public void Validate_FinalNoticeWithUnsubscribeLink_ShouldFail()
    {
        // Act — o aviso final não tem opção de desativação
        var result = _validator.Validate(Request(
            EmailType.InactivityFinalNotice, "Assunto", "A partir de {{dataExclusao}}. [Desativar]({{linkDescadastro}})"));

        // Assert
        Assert.Contains(result.Errors, e => e.ErrorMessage.Contains("{{linkDescadastro}} não pode ser usado"));
    }

    [Fact]
    public void Validate_WithRequiredPlaceholderOnlyInSubject_ShouldFail()
    {
        // Act
        var result = _validator.Validate(Request(EmailType.PasswordReset, "Link: {{link}}", "Olá, {{nome}}!"));

        // Assert
        Assert.Contains(result.Errors, e => e.ErrorMessage == "O conteúdo precisa ter o placeholder {{link}}.");
    }

    [Theory]
    [InlineData("Olá {{nome! {{link}}")]
    [InlineData("Olá nome}}! {{link}}")]
    public void Validate_WithIncompletePlaceholder_ShouldFail(string markdown)
    {
        // Act
        var result = _validator.Validate(Request(markdown: markdown));

        // Assert
        Assert.Contains(result.Errors, e => e.ErrorMessage.StartsWith("Há um placeholder incompleto no conteúdo"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_WithEmptySubject_ShouldFail(string subject)
    {
        // Act
        var result = _validator.Validate(Request(subject: subject));

        // Assert
        Assert.Contains(result.Errors, e => e.ErrorMessage == "Escreva o assunto do e-mail.");
    }

    [Fact]
    public void Validate_WithEmptyBody_ShouldFail()
    {
        // Act
        var result = _validator.Validate(Request(markdown: " "));

        // Assert
        Assert.Contains(result.Errors, e => e.ErrorMessage == "Escreva o conteúdo do e-mail.");
    }

    [Fact]
    public void Validate_WithSubjectWithLineBreak_ShouldFail()
    {
        // Act
        var result = _validator.Validate(Request(subject: "Linha 1\nLinha 2"));

        // Assert
        Assert.Contains(result.Errors, e => e.ErrorMessage == "O assunto deve ficar em uma linha só.");
    }

    [Fact]
    public void Validate_WithTooLongSubjectAndBody_ShouldFail()
    {
        // Act
        var result = _validator.Validate(Request(
            subject: new string('a', EmailTemplateUpdateValidator.MaxSubjectLength + 1),
            markdown: "{{link}}" + new string('a', EmailTemplateUpdateValidator.MaxMarkdownLength)));

        // Assert
        Assert.Contains(result.Errors, e => e.PropertyName == nameof(EmailTemplateUpdateRequestDto.Subject));
        Assert.Contains(result.Errors, e => e.PropertyName == nameof(EmailTemplateUpdateRequestDto.Markdown));
    }

    [Fact]
    public void Validate_WithUnknownType_ShouldFailWithoutCheckingPlaceholders()
    {
        // Act
        var result = _validator.Validate(Request(type: (EmailType)999));

        // Assert
        var error = Assert.Single(result.Errors);
        Assert.Equal("Tipo de e-mail desconhecido.", error.ErrorMessage);
    }
}

public class EmailTemplateSendTestValidatorTests
{
    private readonly EmailTemplateSendTestValidator _validator = new();

    [Theory]
    [InlineData("maria@exemplo.com")]
    [InlineData(" maria.silva+teste@empresa.com.br ")]
    public void Validate_WithSingleAddress_ShouldPass(string email)
    {
        // Act
        var result = _validator.Validate(new EmailTemplateSendTestRequestDto { ToEmail = email });

        // Assert
        Assert.True(result.IsValid);
    }

    [Theory]
    [InlineData("", "Informe o e-mail que vai receber o teste.")]
    [InlineData("maria", "Informe um e-mail válido.")]
    [InlineData("maria@exemplo", "Informe um e-mail válido.")]
    [InlineData("maria@exemplo.com, joao@exemplo.com", "Informe um e-mail válido.")]
    [InlineData("maria@exemplo.com;joao@exemplo.com", "Informe um e-mail válido.")]
    [InlineData("Maria <maria@exemplo.com>", "Informe um e-mail válido.")]
    public void Validate_WithEmptyInvalidOrMultipleAddresses_ShouldFail(string email, string expectedMessage)
    {
        // Act
        var result = _validator.Validate(new EmailTemplateSendTestRequestDto { ToEmail = email });

        // Assert
        Assert.Contains(result.Errors, e => e.ErrorMessage == expectedMessage);
    }

    [Fact]
    public void Validate_WithTooLongAddress_ShouldFail()
    {
        // Act
        var result = _validator.Validate(new EmailTemplateSendTestRequestDto
        {
            ToEmail = new string('a', EmailTemplateSendTestValidator.MaxEmailLength) + "@exemplo.com",
        });

        // Assert
        Assert.Contains(result.Errors, e => e.ErrorMessage.StartsWith("O e-mail deve ter no máximo"));
    }
}
