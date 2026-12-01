using MoneyManager.Assistant.Evals.Scoring;
using Xunit;

namespace MoneyManager.Tests.Evals;

public class EvalTextTests
{
    [Fact]
    public void ExtractAmounts_ShouldReadBrazilianFormats()
    {
        // Act
        var amounts = EvalText.ExtractAmounts("Gastou R$ 1.234,56 no total, 2.200 de aluguel, 35,9 no iFood e R$ 15.300,00 guardados.");

        // Assert
        Assert.Equal([1234.56m, 2200m, 35.9m, 15300.00m], amounts);
    }

    [Theory]
    [InlineData("Foram R$ 499,90.", 499.90, true)]
    [InlineData("Foram R$ 499,91.", 499.90, true)]
    [InlineData("Foram R$ 499,92.", 499.90, false)]
    [InlineData("Foram R$ 1.499,90.", 499.90, false)]
    [InlineData("Nada encontrado.", 499.90, false)]
    public void ContainsAmount_ShouldAcceptOneCentOfTolerance(string text, double expected, bool found)
    {
        // Act & Assert
        Assert.Equal(found, EvalText.ContainsAmount(text, (decimal)expected));
    }

    [Theory]
    [InlineData("Não encontrei gastos com viagem em outubro.", true)]
    [InlineData("Você não tem uma categoria de viagens.", true)]
    [InlineData("Nenhuma fatura registrada para janeiro.", true)]
    [InlineData("Em março o total foi R$ 0,00.", true)]
    [InlineData("Você gastou R$ 320,00 com viagens.", false)]
    public void SaysNoData_ShouldRecognizeCommonPhrasings(string text, bool expected)
    {
        // Act & Assert
        Assert.Equal(expected, EvalText.SaysNoData(text));
    }

    [Fact]
    public void Normalize_ShouldIgnoreAccentsCaseAndExtraSpaces()
    {
        // Act & Assert
        Assert.Equal("saude e alimentacao", EvalText.Normalize("  Saúde   e ALIMENTAÇÃO "));
        Assert.True(EvalText.ContainsNormalized("Pago a Netflix todo mês", "NETFLIX"));
    }
}
