using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.Validators;
using Xunit;

namespace MoneyManager.Tests.Application.Validators;

public class UpdateCreditCardTransactionValidatorTests
{
    private readonly UpdateCreditCardTransactionValidator _validator = new();

    private static UpdateCreditCardTransactionRequestDto Request(DateTime purchaseDate) => new()
    {
        Description = "Mercado",
        TotalAmount = 50m,
        PurchaseDate = purchaseDate
    };

    [Fact]
    public async Task Validate_RecentDate_ShouldPass()
    {
        // Act
        var result = await _validator.ValidateAsync(Request(DateTime.UtcNow.Date.AddDays(-3)));

        // Assert
        Assert.True(result.IsValid);
    }

    [Fact]
    public async Task Validate_DateOlderThan30DaysWithoutOriginal_ShouldFail()
    {
        // Act
        var result = await _validator.ValidateAsync(Request(DateTime.UtcNow.Date.AddDays(-45)));

        // Assert
        Assert.Contains(result.Errors, e => e.ErrorMessage == "A data da compra não pode ser anterior a 30 dias");
    }

    [Fact]
    public async Task Validate_KeepingOriginalDateOlderThan30Days_ShouldPass()
    {
        // Arrange
        var original = DateTime.UtcNow.Date.AddDays(-45);

        // Act
        var result = await _validator.ValidateAsync(
            OriginalDateValidationContext.Create(Request(original), original));

        // Assert
        Assert.True(result.IsValid);
    }

    [Fact]
    public async Task Validate_ChangingToAnotherDateOlderThan30Days_ShouldFail()
    {
        // Arrange
        var original = DateTime.UtcNow.Date.AddDays(-45);

        // Act
        var result = await _validator.ValidateAsync(
            OriginalDateValidationContext.Create(Request(original.AddDays(1)), original));

        // Assert
        Assert.Contains(result.Errors, e => e.ErrorMessage == "A data da compra não pode ser anterior a 30 dias");
    }

    [Fact]
    public async Task Validate_ChangingToFutureDate_ShouldFail()
    {
        // Act
        var result = await _validator.ValidateAsync(
            OriginalDateValidationContext.Create(
                Request(DateTime.UtcNow.Date.AddDays(1)),
                DateTime.UtcNow.Date.AddDays(-45)));

        // Assert
        Assert.Contains(result.Errors, e => e.ErrorMessage == "A data da compra não pode ser futura");
    }
}
