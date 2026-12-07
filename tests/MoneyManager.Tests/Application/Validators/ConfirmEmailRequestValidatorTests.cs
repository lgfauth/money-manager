using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.Validators;
using Xunit;

namespace MoneyManager.Tests.Application.Validators;

public class ConfirmEmailRequestValidatorTests
{
    private readonly ConfirmEmailRequestValidator _validator = new();

    [Fact]
    public void Validate_WithGeneratedToken_ShouldPass()
    {
        // Act
        var result = _validator.Validate(new ConfirmEmailRequestDto { Token = new string('a', 43) });

        // Assert
        Assert.True(result.IsValid);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_WithoutToken_ShouldFail(string token)
    {
        // Act
        var result = _validator.Validate(new ConfirmEmailRequestDto { Token = token });

        // Assert
        Assert.Contains(result.Errors, e => e.ErrorMessage == "Token obrigatório");
    }

    [Fact]
    public void Validate_WithAbsurdlyLongToken_ShouldFail()
    {
        // Act
        var result = _validator.Validate(new ConfirmEmailRequestDto
        {
            Token = new string('a', ConfirmEmailRequestValidator.MaxTokenLength + 1),
        });

        // Assert
        Assert.Contains(result.Errors, e => e.ErrorMessage == "Token inválido");
    }
}
