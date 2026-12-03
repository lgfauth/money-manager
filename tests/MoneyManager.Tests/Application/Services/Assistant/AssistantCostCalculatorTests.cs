using Microsoft.Extensions.Configuration;
using MoneyManager.Application.Services.Assistant;
using MoneyManager.Infrastructure.Services.AI;
using Xunit;

namespace MoneyManager.Tests.Application.Services.Assistant;

public class AssistantCostCalculatorTests
{
    private const string Model = "modelo-teste";

    private static AssistantCostCalculator CreateCalculator() => new(new AssistantOptions
    {
        Pricing =
        {
            [Model] = new AssistantModelPricing
            {
                InputPerMillionTokens = 1.00m,
                OutputPerMillionTokens = 5.00m,
                CacheWritePerMillionTokens = 1.25m,
                CacheReadPerMillionTokens = 0.10m,
            },
        },
    });

    [Fact]
    public void CalculateCostUsd_ShouldSumEachTokenTypeWithItsOwnPrice()
    {
        // Arrange
        var calculator = CreateCalculator();
        var usage = new AssistantTokenUsage(
            InputTokens: 1_000_000,
            OutputTokens: 200_000,
            CacheCreationInputTokens: 400_000,
            CacheReadInputTokens: 2_000_000);

        // Act
        var cost = calculator.CalculateCostUsd(Model, usage);

        // Assert — 1,00 + 1,00 (saída) + 0,50 (escrita de cache) + 0,20 (leitura de cache)
        Assert.Equal(2.70m, cost);
    }

    [Fact]
    public void CalculateCostUsd_WithZeroCacheTokens_ShouldChargeOnlyInputAndOutput()
    {
        // Arrange
        var calculator = CreateCalculator();
        var usage = new AssistantTokenUsage(InputTokens: 2_000, OutputTokens: 300, 0, 0);

        // Act
        var cost = calculator.CalculateCostUsd(Model, usage);

        // Assert — 2.000 × 1,00/1M + 300 × 5,00/1M
        Assert.Equal(0.0035m, cost);
    }

    [Fact]
    public void CalculateCostUsd_ShouldIgnoreModelCase()
    {
        // Arrange
        var calculator = CreateCalculator();

        // Act
        var cost = calculator.CalculateCostUsd("MODELO-TESTE", new AssistantTokenUsage(1_000_000, 0, 0, 0));

        // Assert
        Assert.Equal(1.00m, cost);
    }

    [Theory]
    [InlineData("modelo-sem-preco")]
    [InlineData("")]
    [InlineData("   ")]
    public void CalculateCostUsd_WithModelWithoutPricing_ShouldReturnNullWithoutThrowing(string model)
    {
        // Arrange
        var calculator = CreateCalculator();

        // Act
        var cost = calculator.CalculateCostUsd(model, new AssistantTokenUsage(1_000, 100, 0, 0));

        // Assert
        Assert.Null(cost);
        Assert.False(calculator.HasPricing(model));
    }

    [Fact]
    public void CalculateCostUsd_WithNegativeTokens_ShouldThrow()
    {
        // Arrange
        var calculator = CreateCalculator();

        // Act & Assert
        Assert.Throws<ArgumentOutOfRangeException>(
            () => calculator.CalculateCostUsd(Model, new AssistantTokenUsage(-1, 0, 0, 0)));
    }

    [Fact]
    public void Add_ShouldSumEachTokenType()
    {
        // Arrange
        var first = new AssistantTokenUsage(10, 20, 30, 40);
        var second = new AssistantTokenUsage(1, 2, 3, 4);

        // Act
        var total = first.Add(second);

        // Assert
        Assert.Equal(new AssistantTokenUsage(11, 22, 33, 44), total);
    }

    [Fact]
    public void AssistantOptions_Default_ShouldAllow8000OutputTokens()
    {
        // Act
        var options = new AssistantOptions();

        // Assert — especificação 010: espaço para propor várias recategorizações numa resposta
        Assert.Equal(8000, options.MaxOutputTokens);
        Assert.Equal(18, options.MaxRecategorizationsPerAnswer);
        Assert.Equal(60, options.TimeoutSeconds);
    }

    [Fact]
    public void ApiConfiguration_ShouldBindPricingAndPriceTheDefaultModel()
    {
        // Arrange — appsettings.json real da API Operacional
        var configuration = new ConfigurationBuilder()
            .AddJsonFile(FindApiAppSettings(), optional: false)
            .Build();

        // Act
        var options = configuration.GetSection(AssistantOptions.SectionName).Get<AssistantOptions>()!;
        var calculator = new AssistantCostCalculator(options);

        // Assert — o modelo padrão das configurações iniciais precisa ter preço
        Assert.True(calculator.HasPricing(AnthropicSettings.DefaultModel));
        Assert.Equal(6, options.MaxIterations);
        Assert.Equal(60, options.TimeoutSeconds);
        Assert.Equal(2, options.MaxRetries);
        Assert.Equal(10, options.HistoryMessages);
        Assert.Equal(500, options.MaxQuestionLength);
        Assert.Equal(8000, options.MaxOutputTokens);
        Assert.Equal(18, options.MaxRecategorizationsPerAnswer);
        Assert.All(options.Pricing.Values, price =>
        {
            Assert.True(price.InputPerMillionTokens > 0);
            Assert.True(price.OutputPerMillionTokens > 0);
            Assert.True(price.CacheWritePerMillionTokens > 0);
            Assert.True(price.CacheReadPerMillionTokens > 0);
        });
    }

    private static string FindApiAppSettings()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "MoneyManager.sln")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        return Path.Combine(directory!.FullName, "src", "APIs", "MoneyManager.Api.Operational", "appsettings.json");
    }
}
