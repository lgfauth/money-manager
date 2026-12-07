using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.Validators;
using Xunit;

namespace MoneyManager.Tests.Application.Validators;

public class PasswordResetValidatorsTests
{
    private const string StrongPassword = "SenhaNova#2026x";

    private readonly ForgotPasswordRequestValidator _forgotValidator = new();
    private readonly ResetPasswordRequestValidator _resetValidator = new();

    // --- Pedido do link ---

    [Fact]
    public void ForgotPassword_WithValidEmail_ShouldPass()
    {
        // Act
        var result = _forgotValidator.Validate(new ForgotPasswordRequestDto { Email = "ana@exemplo.com" });

        // Assert
        Assert.True(result.IsValid);
    }

    [Theory]
    [InlineData("", "E-mail obrigatório")]
    [InlineData("nao-e-email", "E-mail inválido")]
    public void ForgotPassword_WithMissingOrInvalidEmail_ShouldFail(string email, string message)
    {
        // Act
        var result = _forgotValidator.Validate(new ForgotPasswordRequestDto { Email = email });

        // Assert
        Assert.Contains(result.Errors, e => e.ErrorMessage == message);
    }

    [Fact]
    public void ForgotPassword_WithEmailLongerThanAllowed_ShouldFail()
    {
        // Act
        var result = _forgotValidator.Validate(new ForgotPasswordRequestDto
        {
            Email = new string('a', ForgotPasswordRequestValidator.MaxEmailLength) + "@exemplo.com",
        });

        // Assert
        Assert.Contains(result.Errors, e => e.ErrorMessage == "E-mail inválido");
    }

    // --- Nova senha ---

    [Fact]
    public void ResetPassword_WithTokenAndStrongPassword_ShouldPass()
    {
        // Act
        var result = _resetValidator.Validate(new ResetPasswordRequestDto { Token = new string('a', 43), NewPassword = StrongPassword });

        // Assert
        Assert.True(result.IsValid);
    }

    [Theory]
    [InlineData("", "Nova senha obrigatória")]
    [InlineData("Curta#1", "A senha deve ter pelo menos 12 caracteres")]
    [InlineData("semmaiuscula#2026", "A senha deve ter pelo menos uma letra maiúscula")]
    [InlineData("SemNumeroAqui#", "A senha deve ter pelo menos um número")]
    [InlineData("SemEspecial2026", "A senha deve ter pelo menos um caractere especial")]
    public void ResetPassword_WithPasswordOutsideTheRules_ShouldFailWithTheRuleMessage(string password, string message)
    {
        // Act
        var result = _resetValidator.Validate(new ResetPasswordRequestDto { Token = "token", NewPassword = password });

        // Assert
        Assert.Contains(result.Errors, e => e.ErrorMessage == message);
    }

    [Theory]
    [InlineData("", "Token obrigatório")]
    [InlineData(null, "Token inválido")]
    public void ResetPassword_WithMissingOrAbsurdToken_ShouldFail(string? token, string message)
    {
        // Act
        var result = _resetValidator.Validate(new ResetPasswordRequestDto
        {
            Token = token ?? new string('a', ConfirmEmailRequestValidator.MaxTokenLength + 1),
            NewPassword = StrongPassword,
        });

        // Assert
        Assert.Contains(result.Errors, e => e.ErrorMessage == message);
    }

    // --- Mesmas regras no cadastro ---

    [Theory]
    [InlineData("Curta#1", "A senha deve ter pelo menos 12 caracteres")]
    [InlineData("SemEspecial2026", "A senha deve ter pelo menos um caractere especial")]
    public void Register_ShouldUseTheSamePasswordRules(string password, string message)
    {
        // Act
        var result = new RegisterRequestValidator().Validate(new RegisterRequestDto
        {
            Name = "Ana Silva",
            Email = "ana@exemplo.com",
            Password = password,
        });

        // Assert
        Assert.Contains(result.Errors, e => e.ErrorMessage == message);
    }

    [Fact]
    public void Register_WithStrongPassword_ShouldPass()
    {
        // Act
        var result = new RegisterRequestValidator().Validate(new RegisterRequestDto
        {
            Name = "Ana Silva",
            Email = "ana@exemplo.com",
            Password = StrongPassword,
        });

        // Assert
        Assert.True(result.IsValid);
    }
}
