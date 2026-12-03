using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.Validators;
using Xunit;

namespace MoneyManager.Tests.Application.Validators;

public class ConfirmStatementImportValidatorTests
{
    private readonly ConfirmStatementImportValidator _validator = new();

    private static ConfirmStatementImportItemRequestDto Item(string id = "a", string type = "Expense") => new()
    {
        Id = id,
        Date = new DateTime(2026, 11, 20),
        Description = "PADARIA",
        Amount = 10m,
        Type = type
    };

    private async Task<string[]> ErrorsOf(params ConfirmStatementImportItemRequestDto[] items)
    {
        var result = await _validator.ValidateAsync(new ConfirmStatementImportRequestDto { Items = [.. items] });
        return result.Errors.Select(e => e.ErrorMessage).ToArray();
    }

    [Fact]
    public async Task Validate_WithIncomeAndExpenseItems_ShouldPass()
    {
        // Act & Assert
        Assert.Empty(await ErrorsOf(Item("a", "Expense"), Item("b", "Income")));
    }

    [Fact]
    public async Task Validate_WithoutItems_ShouldFail()
    {
        // Act & Assert
        Assert.Contains("Selecione ao menos um lançamento para importar.", await ErrorsOf());
    }

    [Fact]
    public async Task Validate_WithRepeatedItem_ShouldFail()
    {
        // Act & Assert
        Assert.Contains("O mesmo lançamento foi enviado mais de uma vez.", await ErrorsOf(Item("a"), Item("a")));
    }

    [Theory]
    [InlineData("Transfer")]
    [InlineData("income")]
    [InlineData("")]
    public async Task Validate_WithTypeOtherThanIncomeOrExpense_ShouldFail(string type)
    {
        // Act & Assert
        Assert.Contains("Escolha se o lançamento é receita ou despesa.", await ErrorsOf(Item("a", type)));
    }

    [Fact]
    public async Task Validate_WithoutIdOrWithLongDescription_ShouldFail()
    {
        // Arrange
        var item = Item("");
        item.Description = new string('x', ConfirmStatementImportValidator.MaxDescriptionLength + 1);

        // Act
        var errors = await ErrorsOf(item);

        // Assert
        Assert.Contains("Lançamento sem identificador.", errors);
        Assert.Contains("A descrição pode ter no máximo 500 caracteres.", errors);
    }
}
