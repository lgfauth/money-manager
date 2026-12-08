using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.Validators;
using Xunit;

namespace MoneyManager.Tests.Application.Validators;

public class InactiveAccountDeletionRequestValidatorTests
{
    private readonly InactiveAccountDeletionRequestValidator _validator = new();

    [Fact]
    public void Validate_WithEmailAndReasonOfTenCharacters_ShouldPass()
    {
        // Act
        var result = _validator.Validate(new InactiveAccountDeletionRequestDto
        {
            ConfirmEmail = "pessoa@exemplo.com",
            Reason = "1234567890",
        });

        // Assert
        Assert.True(result.IsValid);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_WithoutEmail_ShouldFail(string email)
    {
        // Act
        var result = _validator.Validate(new InactiveAccountDeletionRequestDto { ConfirmEmail = email, Reason = "Conta inativa há muito tempo" });

        // Assert
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.ErrorMessage == "Digite o e-mail do usuário para confirmar a exclusão.");
    }

    [Theory]
    [InlineData("")]
    [InlineData("123456789")]
    [InlineData("   123456789   ")]
    public void Validate_WithReasonShorterThanTenCharactersWithoutTheEdges_ShouldFail(string reason)
    {
        // Act
        var result = _validator.Validate(new InactiveAccountDeletionRequestDto { ConfirmEmail = "pessoa@exemplo.com", Reason = reason });

        // Assert
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.ErrorMessage == "O motivo deve ter pelo menos 10 caracteres.");
    }

    [Fact]
    public void Validate_WithReasonLongerThanTheLimit_ShouldFail()
    {
        // Act
        var result = _validator.Validate(new InactiveAccountDeletionRequestDto
        {
            ConfirmEmail = "pessoa@exemplo.com",
            Reason = new string('a', InactiveAccountDeletionRequestValidator.MaxReasonLength + 1),
        });

        // Assert
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.ErrorMessage == "O motivo deve ter no máximo 500 caracteres.");
    }

    [Fact]
    public void Validate_WithNullFields_ShouldFailWithoutThrowing()
    {
        // Act
        var result = _validator.Validate(new InactiveAccountDeletionRequestDto { ConfirmEmail = null!, Reason = null! });

        // Assert
        Assert.False(result.IsValid);
        Assert.Equal(2, result.Errors.Count);
    }
}
