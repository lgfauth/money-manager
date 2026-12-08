using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.Validators;
using Xunit;

namespace MoneyManager.Tests.Application.Validators;

public class InactivityReminderOptOutRequestValidatorTests
{
    private readonly InactivityReminderOptOutRequestValidator _validator = new();

    [Fact]
    public void Validate_WithToken_ShouldBeValid()
    {
        Assert.True(_validator.Validate(new InactivityReminderOptOutRequestDto { Token = new string('a', 43) }).IsValid);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_WithoutToken_ShouldBeInvalid(string token)
    {
        Assert.False(_validator.Validate(new InactivityReminderOptOutRequestDto { Token = token }).IsValid);
    }

    [Fact]
    public void Validate_WithTooLongToken_ShouldBeInvalid()
    {
        var token = new string('a', ConfirmEmailRequestValidator.MaxTokenLength + 1);
        Assert.False(_validator.Validate(new InactivityReminderOptOutRequestDto { Token = token }).IsValid);
    }
}
