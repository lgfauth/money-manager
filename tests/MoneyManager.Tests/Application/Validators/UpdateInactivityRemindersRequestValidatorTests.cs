using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.Validators;
using Xunit;

namespace MoneyManager.Tests.Application.Validators;

public class UpdateInactivityRemindersRequestValidatorTests
{
    private readonly UpdateInactivityRemindersRequestValidator _validator = new();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Validate_WithValue_ShouldBeValid(bool enabled)
    {
        // Act
        var result = _validator.Validate(new UpdateInactivityRemindersRequestDto { Enabled = enabled });

        // Assert
        Assert.True(result.IsValid);
    }

    [Fact]
    public void Validate_WithoutValue_ShouldBeInvalid()
    {
        // Act
        var result = _validator.Validate(new UpdateInactivityRemindersRequestDto());

        // Assert
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.PropertyName == nameof(UpdateInactivityRemindersRequestDto.Enabled));
    }
}
