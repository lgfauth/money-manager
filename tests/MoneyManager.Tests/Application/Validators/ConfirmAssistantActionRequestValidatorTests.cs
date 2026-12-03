using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.Validators;
using Xunit;

namespace MoneyManager.Tests.Application.Validators;

public class ConfirmAssistantActionRequestValidatorTests
{
    private readonly ConfirmAssistantActionRequestValidator _validator = new();

    [Fact]
    public async Task Validate_WithoutList_ShouldPassToConfirmEverything()
    {
        // Act
        var result = await _validator.ValidateAsync(new ConfirmAssistantActionRequestDto());

        // Assert
        Assert.True(result.IsValid);
    }

    [Fact]
    public async Task Validate_WithValidIds_ShouldPass()
    {
        // Arrange
        var request = new ConfirmAssistantActionRequestDto { TransactionIds = ["64b7f0c2a1b2c3d4e5f60718", "64b7f0c2a1b2c3d4e5f60719"] };

        // Act
        var result = await _validator.ValidateAsync(request);

        // Assert
        Assert.True(result.IsValid);
    }

    [Fact]
    public async Task Validate_WithEmptyList_ShouldFail()
    {
        // Act
        var result = await _validator.ValidateAsync(new ConfirmAssistantActionRequestDto { TransactionIds = [] });

        // Assert
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, error => error.ErrorMessage == "Selecione ao menos uma transação para confirmar.");
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("64b7f0c2a1b2c3d4e5f6071Z")]
    public async Task Validate_WithMalformedId_ShouldFail(string id)
    {
        // Act
        var result = await _validator.ValidateAsync(new ConfirmAssistantActionRequestDto { TransactionIds = [id] });

        // Assert
        Assert.False(result.IsValid);
    }

    [Fact]
    public async Task Validate_WithMoreThanFiftyIds_ShouldFail()
    {
        // Arrange
        var ids = Enumerable.Range(0, 51).Select(i => $"64b7f0c2a1b2c3d4e5f6{i:D4}").ToList();

        // Act
        var result = await _validator.ValidateAsync(new ConfirmAssistantActionRequestDto { TransactionIds = ids });

        // Assert
        Assert.False(result.IsValid);
    }
}
