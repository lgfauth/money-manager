using MoneyManager.Application.Services;
using Xunit;

namespace MoneyManager.Tests.Application.Services;

public class StatementImportTextTests
{
    [Theory]
    [InlineData("PIX ENVIADO JOAO", "pix enviado joão")]
    [InlineData("Aluguel (Recorrente)", "ALUGUEL")]
    [InlineData("Netflix (recorrente)", "NETFLIX.COM")]
    [InlineData("PADARIA", "COMPRA CARTAO PADARIA SAO JOAO")]
    [InlineData("Mercado Extra", "EXTRA HIPER 1234")]
    [InlineData("PIX", "PIX ENVIADO MARIA SILVA")]
    [InlineData("Pagamento fatura Nubank (2026-11)", "PAGTO FATURA NUBANK")]
    public void LookAlike_WithSameMerchantOrPerson_ShouldBeTrue(string a, string b)
    {
        // Act & Assert
        Assert.True(StatementImportText.LookAlike(a, b));
        Assert.True(StatementImportText.LookAlike(b, a));
    }

    [Theory]
    [InlineData("PIX ENVIADO JOAO", "PIX ENVIADO MARIA")]
    [InlineData("TED RECEBIDA PARA CONTA", "PIX RECEBIDO")]
    [InlineData("PIX", "PIX ENVIADO")]
    [InlineData("PADARIA BOM PAO LTDA", "MERCADO CENTRAL LTDA")]
    [InlineData("TARIFA PACOTE", "SALARIO EMPRESA")]
    [InlineData("", "PADARIA")]
    [InlineData(null, "PADARIA")]
    public void LookAlike_WithDifferentOrOnlyGenericWords_ShouldBeFalse(string? a, string b)
    {
        // Act & Assert
        Assert.False(StatementImportText.LookAlike(a, b));
    }

    [Fact]
    public void LookAlike_WithOnlyGenericWordsButEqual_ShouldBeTrue()
    {
        // Act & Assert — sem palavra significativa dos dois lados, a igualdade ainda conta
        Assert.True(StatementImportText.LookAlike("PIX ENVIADO", "Pix enviado."));
    }

    [Fact]
    public void LookAlike_ShouldNotMatchPartOfAWord()
    {
        // Act & Assert — "PIXEL" não contém a palavra "PIX"
        Assert.False(StatementImportText.LookAlike("PIX ENVIADO", "PIXEL STUDIO"));
    }

    [Fact]
    public void NormalizeDescription_ShouldRemoveRecurringSuffix()
    {
        // Act & Assert
        Assert.Equal("ACADEMIA", StatementImportText.NormalizeDescription("Academia (Recorrente)"));
        Assert.Equal("", StatementImportText.NormalizeDescription("  "));
    }
}
