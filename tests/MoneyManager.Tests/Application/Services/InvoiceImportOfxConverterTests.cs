using MoneyManager.Application.Services;
using MoneyManager.Domain.Enums;
using Xunit;

namespace MoneyManager.Tests.Application.Services;

public class InvoiceImportOfxConverterTests
{
    private static OfxStatementTransaction Tx(decimal amount, string description, int day = 10, string? fitId = null) =>
        new(new DateTime(2026, 11, day, 0, 0, 0, DateTimeKind.Utc), amount, description, fitId, amount < 0 ? "DEBIT" : "CREDIT");

    private static InvoiceDocumentAnalysisResultDto Convert(params OfxStatementTransaction[] transactions) =>
        InvoiceImportOfxConverter.Convert(new OfxCreditCardStatement("NU PAGAMENTOS S.A.", null, null, transactions));

    [Fact]
    public void Convert_ShouldMapInvoiceWithoutClosingDueHolderOrCardDigits()
    {
        // Act
        var result = Convert(Tx(-10m, "Padaria"));

        // Assert
        Assert.True(result.IsOfx);
        Assert.Equal("NU PAGAMENTOS S.A.", result.Invoice.Issuer);
        Assert.Null(result.Invoice.CardLastDigits);
        Assert.Null(result.Invoice.ClosingDate);
        Assert.Null(result.Invoice.DueDate);
        Assert.Null(result.Invoice.TotalAmount);
        Assert.Null(result.Invoice.PeriodTotalAmount);
        Assert.False(result.Invoice.IsOpenOrPartial);
        Assert.Empty(result.Issues);
        Assert.Null(result.Sections);
    }

    [Fact]
    public void Convert_NegativeAmount_ShouldBePurchaseWithAbsoluteValue()
    {
        // Act
        var item = Assert.Single(Convert(Tx(-29.90m, "Pix no Crédito", day: 7)).Items);

        // Assert
        Assert.Equal(CreditCardTransactionType.Purchase, item.Type);
        Assert.Equal(29.90m, item.Amount);
        Assert.Equal("Pix no Crédito", item.Description);
        Assert.Equal(new InvoiceDocumentDateDto(7, 11, 2026), item.Date);
        Assert.Null(item.HolderName);
        Assert.Equal(InvoiceImportHolderType.Unknown, item.HolderType);
        Assert.Null(item.CardLastDigits);
        Assert.Null(item.CategoryHint);
        Assert.Null(item.Source);
        Assert.Null(item.InstallmentNumber);
        Assert.Null(item.TotalInstallments);
    }

    [Theory]
    [InlineData("Pagamento recebido")]
    [InlineData("PAGAMENTO EFETUADO")]
    [InlineData("Pagamento")]
    [InlineData("Pagto fatura")]
    [InlineData("pgto. recebido")]
    public void Convert_PositiveInvoicePayment_ShouldBeIgnored(string description)
    {
        // Act
        var result = Convert(Tx(350m, description), Tx(-10m, "Padaria"));

        // Assert
        var item = Assert.Single(result.Items);
        Assert.Equal("Padaria", item.Description);
    }

    [Theory]
    [InlineData("Estorno de \"Loja X\"")]
    [InlineData("Crédito de Pagamento parcial")]
    [InlineData("Pg *Loja")]
    public void Convert_OtherPositiveAmount_ShouldBeRefund(string description)
    {
        // Act
        var item = Assert.Single(Convert(Tx(10.30m, description)).Items);

        // Assert
        Assert.Equal(CreditCardTransactionType.Refund, item.Type);
        Assert.Equal(10.30m, item.Amount);
    }

    [Fact]
    public void Convert_NegativeAmountWithPaymentText_ShouldStillBePurchase()
    {
        // Act
        var item = Assert.Single(Convert(Tx(-15m, "Pagamento de boleto via cartão")).Items);

        // Assert
        Assert.Equal(CreditCardTransactionType.Purchase, item.Type);
    }

    [Fact]
    public void Convert_OnlyPayments_ShouldProduceNoItems()
    {
        // Act
        var result = Convert(Tx(350m, "Pagamento recebido"));

        // Assert
        Assert.Empty(result.Items);
    }

    [Fact]
    public void Convert_ZeroAmount_ShouldKeepItemWithZero()
    {
        // Act
        var item = Assert.Single(Convert(Tx(0m, "Ajuste")).Items);

        // Assert
        Assert.Equal(0m, item.Amount);
        Assert.Equal(CreditCardTransactionType.Purchase, item.Type);
    }

    [Fact]
    public void Convert_RepeatedItemsOnSameDay_ShouldKeepBoth()
    {
        // Act
        var result = Convert(Tx(-29.90m, "Pix no Crédito", fitId: "a"), Tx(-29.90m, "Pix no Crédito", fitId: "b"));

        // Assert
        Assert.Equal(2, result.Items.Count);
        Assert.All(result.Items, i => Assert.Equal(29.90m, i.Amount));
    }

    [Fact]
    public void Convert_WithoutDate_ShouldKeepItemWithoutDate()
    {
        // Act
        var item = Assert.Single(InvoiceImportOfxConverter.Convert(new OfxCreditCardStatement(
            null, null, null, [new OfxStatementTransaction(null, -5m, "Loja", null, "DEBIT")])).Items);

        // Assert
        Assert.Null(item.Date);
    }

    // --- Parcelas ---

    [Theory]
    [InlineData("Pg *Anhanguera Educaci - Parcela 9/10", "Pg *Anhanguera Educaci", 9, 10)]
    [InlineData("Loja - Parcela 9/10", "Loja", 9, 10)]
    [InlineData("Loja Parcela 2 de 6", "Loja", 2, 6)]
    [InlineData("LOJA PARC 03/12", "LOJA", 3, 12)]
    [InlineData("Loja 1/3", "Loja", 1, 3)]
    [InlineData("Loja – 4/4", "Loja", 4, 4)]
    public void SplitInstallment_WithInstallmentSuffix_ShouldFillAndCleanDescription(
        string description, string expected, int installment, int total)
    {
        // Act
        var (clean, number, count) = InvoiceImportOfxConverter.SplitInstallment(description);

        // Assert
        Assert.Equal(expected, clean);
        Assert.Equal(installment, number);
        Assert.Equal(total, count);
    }

    [Theory]
    [InlineData("Loja 12/10")]       // atual maior que o total
    [InlineData("Loja 0/3")]         // atual zero
    [InlineData("Loja 1/1")]         // à vista
    [InlineData("Loja 9/10 Centro")] // parcela fora do fim
    [InlineData("Loja9/10")]         // grudado na palavra
    [InlineData("Uber Trip")]
    public void SplitInstallment_WithoutValidSuffix_ShouldKeepDescription(string description)
    {
        // Act
        var (clean, number, count) = InvoiceImportOfxConverter.SplitInstallment(description);

        // Assert
        Assert.Equal(description, clean);
        Assert.Null(number);
        Assert.Null(count);
    }

    [Fact]
    public void SplitInstallment_OnlyInstallmentText_ShouldKeepDescriptionAndFillInstallment()
    {
        // Act
        var (clean, number, count) = InvoiceImportOfxConverter.SplitInstallment("Parcela 2/5");

        // Assert
        Assert.Equal("Parcela 2/5", clean);
        Assert.Equal(2, number);
        Assert.Equal(5, count);
    }

    [Fact]
    public void Convert_Installment_ShouldFillItem()
    {
        // Act
        var item = Assert.Single(Convert(Tx(-120.50m, "Pg *Anhanguera Educaci - Parcela 9/10", day: 3)).Items);

        // Assert
        Assert.Equal("Pg *Anhanguera Educaci", item.Description);
        Assert.Equal(9, item.InstallmentNumber);
        Assert.Equal(10, item.TotalInstallments);
    }
}
