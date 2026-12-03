using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.Validators;
using MoneyManager.Domain.Enums;
using Xunit;

namespace MoneyManager.Tests.Application.Validators;

public class CreateTransactionValidatorTests
{
    private readonly CreateTransactionValidator _validator = new();

    private static CreateTransactionRequestDto Request() => new()
    {
        AccountId = "acc-1",
        Type = TransactionType.Expense,
        Amount = 10m,
        Date = DateTime.UtcNow.Date,
        Description = "Mercado"
    };

    [Fact]
    public async Task Validate_ManualTransaction_ShouldPass()
    {
        // Act
        var result = await _validator.ValidateAsync(Request());

        // Assert
        Assert.True(result.IsValid);
    }

    [Fact]
    public async Task Validate_WithStatementImportSource_ShouldFail()
    {
        // Arrange
        var request = Request();
        request.Source = "statement_import";

        // Act
        var result = await _validator.ValidateAsync(request);

        // Assert
        Assert.Contains(result.Errors, e => e.ErrorMessage == "Origem de transação inválida");
    }

    [Theory]
    [InlineData("import-1", null)]
    [InlineData(null, "fp-1")]
    public async Task Validate_WithStatementImportFields_ShouldFail(string? importId, string? fingerprint)
    {
        // Arrange
        var request = Request();
        request.StatementImportId = importId;
        request.ImportFingerprint = fingerprint;

        // Act
        var result = await _validator.ValidateAsync(request);

        // Assert
        Assert.Contains(result.Errors, e => e.ErrorMessage == "Campos de importação de extrato não são aceitos neste cadastro");
    }
}
