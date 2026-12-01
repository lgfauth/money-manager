using System.Text.Json;
using MoneyManager.Application.Services.Assistant;
using MoneyManager.Application.Services.Assistant.Tools;
using MoneyManager.Application.Validators;
using MoneyManager.Domain.Enums;
using Xunit;
using static MoneyManager.Tests.Application.Services.Assistant.AssistantToolScenario;

namespace MoneyManager.Tests.Application.Services.Assistant;

public class DetectRecurrencesToolTests
{
    private static readonly ToolContext Context = new(UserId);

    private readonly AssistantToolScenario _scenario = new();

    public DetectRecurrencesToolTests()
    {
        _scenario.AddAccount(UserId, "acc-a", "Conta Corrente");
        _scenario.AddCard(UserId, "card-a", "Visa");
        _scenario.AddCategory(UserId, "subs", "Assinaturas");
        _scenario.AddCategory(UserId, "salary", "Salário", CategoryType.Income);
        _scenario.AddCategory(UserId, "transport", "Transporte");

        // Hoje é 01/12/2026: o padrão analisa setembro, outubro e novembro
        // Assinatura no cartão, com código e data na descrição e pequena variação de valor
        _scenario.AddCardPurchase(UserId, "card-a", new DateTime(2026, 9, 15), 55.90m, "subs", "NETFLIX.COM 0915 SP");
        _scenario.AddCardPurchase(UserId, "card-a", new DateTime(2026, 10, 15), 55.90m, "subs", "Netflix.com 1015 SP");
        _scenario.AddCardPurchase(UserId, "card-a", new DateTime(2026, 11, 15), 59.90m, "subs", "NETFLIX.COM 1115 SP");
        // Salário na conta
        _scenario.AddTransaction(UserId, "acc-a", new DateTime(2026, 9, 5), 5000m, TransactionType.Income, "salary", "SALARIO EMPRESA X 09/2026");
        _scenario.AddTransaction(UserId, "acc-a", new DateTime(2026, 10, 5), 5000m, TransactionType.Income, "salary", "SALARIO EMPRESA X 10/2026");
        _scenario.AddTransaction(UserId, "acc-a", new DateTime(2026, 11, 5), 5100m, TransactionType.Income, "salary", "SALARIO EMPRESA X 11/2026");
        // Uber: todo mês, mas com valores muito diferentes
        _scenario.AddCardPurchase(UserId, "card-a", new DateTime(2026, 9, 3), 18m, "transport", "UBER TRIP");
        _scenario.AddCardPurchase(UserId, "card-a", new DateTime(2026, 10, 3), 45m, "transport", "UBER TRIP");
        _scenario.AddCardPurchase(UserId, "card-a", new DateTime(2026, 11, 3), 22m, "transport", "UBER TRIP");
        // Academia: só em dois dos três meses
        _scenario.AddTransaction(UserId, "acc-a", new DateTime(2026, 10, 10), 99m, description: "ACADEMIA FIT");
        _scenario.AddTransaction(UserId, "acc-a", new DateTime(2026, 11, 10), 99m, description: "ACADEMIA FIT");
        // Compra parcelada: mesma descrição e valor todo mês, mas não é recorrência
        _scenario.AddCardPurchase(UserId, "card-a", new DateTime(2026, 9, 20), 200m, description: "LOJA TV", installments: 6);
        // Mês atual (incompleto) não entra
        _scenario.AddCardPurchase(UserId, "card-a", new DateTime(2026, 12, 1), 70m, "subs", "SPOTIFY");
    }

    private Task<AssistantToolResult> RunAsync(object arguments)
        => new DetectRecurrencesTool(_scenario.CreateUnitOfWork(), Time, new DetectRecurrencesToolValidator())
            .ExecuteAsync(Context, Args(arguments), CancellationToken.None);

    private static List<JsonElement> Recurrences(AssistantToolResult result)
        => ParseContent(result).GetProperty("recorrencias").EnumerateArray().ToList();

    [Fact]
    public async Task ExecuteAsync_ShouldDetectStableMonthlyEntriesOnly()
    {
        // Act
        var result = await RunAsync(new { });

        // Assert
        Assert.False(result.IsError);
        var content = ParseContent(result);
        Assert.Equal("2026-09-01", content.GetProperty("periodo").GetProperty("inicio").GetString());
        Assert.Equal("2026-11-30", content.GetProperty("periodo").GetProperty("fim").GetString());
        Assert.Equal(3, content.GetProperty("mesesAnalisados").GetInt32());

        var recurrences = Recurrences(result);
        Assert.Equal(["SALARIO EMPRESA X 11/2026", "NETFLIX.COM 1115 SP"], recurrences.Select(r => r.GetProperty("descricao").GetString()));

        var netflix = recurrences[1];
        Assert.Equal("despesa", netflix.GetProperty("movimento").GetString());
        Assert.Equal(57.23m, netflix.GetProperty("valorMedio").GetDecimal());
        Assert.Equal(57.23m, netflix.GetProperty("mediaMensal").GetDecimal());
        Assert.Equal(3, netflix.GetProperty("quantidade").GetInt32());
        Assert.Equal(["2026-09", "2026-10", "2026-11"], netflix.GetProperty("meses").EnumerateArray().Select(m => m.GetString()));
        Assert.Equal("Cartão Visa", netflix.GetProperty("origem").GetString());
        Assert.Equal("Assinaturas", netflix.GetProperty("categoria").GetString());
        Assert.Equal("2026-11-15", netflix.GetProperty("ultimaData").GetString());

        var salary = recurrences[0];
        Assert.Equal("receita", salary.GetProperty("movimento").GetString());
        Assert.Equal("Conta Corrente", salary.GetProperty("origem").GetString());

        Assert.Equal(57.23m, content.GetProperty("totalMensalDespesas").GetDecimal());
        Assert.Equal(5033.33m, content.GetProperty("totalMensalReceitas").GetDecimal());
        Assert.DoesNotContain("UBER", result.ModelContent);
        Assert.DoesNotContain("ACADEMIA", result.ModelContent);
        Assert.DoesNotContain("LOJA TV", result.ModelContent);
        Assert.DoesNotContain("SPOTIFY", result.ModelContent);
    }

    [Fact]
    public async Task ExecuteAsync_WithTwoMonths_ShouldAnalyzeOnlyOctoberAndNovember()
    {
        // Act
        var result = await RunAsync(new { meses = 2 });

        // Assert: a academia passa a contar
        var recurrences = Recurrences(result);
        Assert.Contains(recurrences, r => r.GetProperty("descricao").GetString() == "ACADEMIA FIT");
        Assert.Equal("2026-10-01", ParseContent(result).GetProperty("periodo").GetProperty("inicio").GetString());
    }

    [Fact]
    public async Task ExecuteAsync_ShouldBuildDisplayAndSourceForAnalyzedPeriod()
    {
        // Act
        var result = await RunAsync(new { });

        // Assert
        Assert.Equal("Recorrências — 01/09/2026 a 30/11/2026", result.Display!.Title);
        Assert.Equal(2, result.Display.Rows.Count);
        Assert.Equal("3", result.Display.Rows[0]["months"]);
        Assert.Equal(6, result.Source!.ItemCount);
        Assert.Equal(new DateTime(2026, 9, 1), result.Source.StartDate);
        Assert.Equal(new DateTime(2026, 11, 30), result.Source.EndDate);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(13)]
    [InlineData(0)]
    public async Task ExecuteAsync_WithMonthsOutOfRange_ShouldReturnErrorToModel(int months)
    {
        // Act
        var result = await RunAsync(new { meses = months });

        // Assert
        Assert.True(result.IsError);
        Assert.Equal(AssistantToolErrorCodes.InvalidArguments, result.ErrorCode);
        Assert.Contains("meses deve ficar entre 2 e 12", result.ModelContent);
    }

    [Fact]
    public async Task ExecuteAsync_ShouldIgnoreOtherUsersData()
    {
        // Arrange
        _scenario.AddAccount(OtherUserId, "acc-b", "Conta B");
        foreach (var month in new[] { 9, 10, 11 })
            _scenario.AddTransaction(OtherUserId, "acc-b", new DateTime(2026, month, 8), 1200m, description: "ALUGUEL DO OUTRO");

        // Act
        var result = await RunAsync(new { });

        // Assert
        Assert.DoesNotContain("ALUGUEL", result.ModelContent);
        Assert.Equal(2, Recurrences(result).Count);
    }

    [Theory]
    [InlineData("NETFLIX.COM 0915 SP", "netflix com sp")]
    [InlineData("Pagamento  Conta de Luz - CEMIG 10/2026", "pagamento conta de luz cemig")]
    [InlineData("PG*SPOTIFY P3A7C2", "pg spotify")]
    [InlineData("Água & Esgoto", "agua esgoto")]
    [InlineData("12345 06/10", "")]
    [InlineData(null, "")]
    public void NormalizeDescription_ShouldRemoveAccentsDigitsCodesAndPunctuation(string? description, string expected)
    {
        Assert.Equal(expected, DetectRecurrencesTool.NormalizeDescription(description));
    }

    [Theory]
    [InlineData(new[] { 100.0, 110.0, 90.0 }, true)]
    [InlineData(new[] { 100.0, 111.0, 100.0 }, false)]
    [InlineData(new[] { 50.0 }, true)]
    [InlineData(new[] { 0.0, 0.0 }, false)]
    public void IsStable_ShouldAcceptVariationUpToTenPercentOfMedian(double[] values, bool expected)
    {
        Assert.Equal(expected, DetectRecurrencesTool.IsStable(values.Select(value => (decimal)value).ToList()));
    }
}
