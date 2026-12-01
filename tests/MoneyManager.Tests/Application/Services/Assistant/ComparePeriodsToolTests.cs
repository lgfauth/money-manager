using System.Text.Json;
using MoneyManager.Application.Services.Assistant;
using MoneyManager.Application.Services.Assistant.Tools;
using MoneyManager.Application.Validators;
using MoneyManager.Domain.Enums;
using Xunit;
using static MoneyManager.Tests.Application.Services.Assistant.AssistantToolScenario;

namespace MoneyManager.Tests.Application.Services.Assistant;

public class ComparePeriodsToolTests
{
    private static readonly ToolContext Context = new(UserId);

    private static readonly object October = new { dataInicio = "2026-10-01", dataFim = "2026-10-31" };
    private static readonly object November = new { dataInicio = "2026-11-01", dataFim = "2026-11-30" };

    private readonly AssistantToolScenario _scenario = new();

    public ComparePeriodsToolTests()
    {
        _scenario.AddAccount(UserId, "acc-a", "Conta");
        _scenario.AddCard(UserId, "card-a", "Visa");
        _scenario.AddCategory(UserId, "food", "Alimentação");
        _scenario.AddCategory(UserId, "transport", "Transporte");
        _scenario.AddCategory(UserId, "home", "Moradia");
        _scenario.AddCategory(UserId, "salary", "Salário", CategoryType.Income);

        // Outubro: 500 + 100 + 1000 (moradia) = 1600
        _scenario.AddTransaction(UserId, "acc-a", new DateTime(2026, 10, 5), 500m, categoryId: "food");
        _scenario.AddCardPurchase(UserId, "card-a", new DateTime(2026, 10, 10), 100m, "transport", "Uber");
        _scenario.AddTransaction(UserId, "acc-a", new DateTime(2026, 10, 15), 1000m, categoryId: "home");
        _scenario.AddTransaction(UserId, "acc-a", new DateTime(2026, 10, 5), 5000m, TransactionType.Income, "salary");
        // Novembro: 800 + 1000 (moradia) = 1800; transporte zerado; transferência não entra
        _scenario.AddTransaction(UserId, "acc-a", new DateTime(2026, 11, 5), 800m, categoryId: "food");
        _scenario.AddTransaction(UserId, "acc-a", new DateTime(2026, 11, 15), 1000m, categoryId: "home");
        _scenario.AddTransaction(UserId, "acc-a", new DateTime(2026, 11, 20), 300m, TransactionType.Transfer);
        _scenario.AddTransaction(UserId, "acc-a", new DateTime(2026, 11, 5), 5500m, TransactionType.Income, "salary");
    }

    private Task<AssistantToolResult> RunAsync(object arguments)
        => new ComparePeriodsTool(_scenario.CreateUnitOfWork(), Time, new ComparePeriodsToolValidator())
            .ExecuteAsync(Context, Args(arguments), CancellationToken.None);

    private static JsonElement Category(AssistantToolResult result, string name)
        => ParseContent(result).GetProperty("categorias").EnumerateArray().Single(c => c.GetProperty("categoria").GetString() == name);

    [Fact]
    public async Task ExecuteAsync_ShouldReturnBothTotalsDifferenceAndPercentage()
    {
        // Act
        var result = await RunAsync(new { periodoA = October, periodoB = November });

        // Assert
        Assert.False(result.IsError);
        var content = ParseContent(result);
        Assert.Equal(1600m, content.GetProperty("periodoA").GetProperty("total").GetDecimal());
        Assert.Equal(3, content.GetProperty("periodoA").GetProperty("quantidadeLancamentos").GetInt32());
        Assert.Equal(1800m, content.GetProperty("periodoB").GetProperty("total").GetDecimal());
        Assert.Equal(200m, content.GetProperty("diferenca").GetDecimal());
        Assert.Equal(12.5m, content.GetProperty("percentual").GetDecimal());
        Assert.Equal("despesa", content.GetProperty("movimento").GetString());
    }

    [Fact]
    public async Task ExecuteAsync_ShouldCompareEachCategoryOrderedByLargestChange()
    {
        // Act
        var result = await RunAsync(new { periodoA = October, periodoB = November });

        // Assert
        var categories = ParseContent(result).GetProperty("categorias").EnumerateArray()
            .Select(c => c.GetProperty("categoria").GetString()).ToList();
        Assert.Equal(["Alimentação", "Transporte", "Moradia"], categories);

        var food = Category(result, "Alimentação");
        Assert.Equal(500m, food.GetProperty("totalA").GetDecimal());
        Assert.Equal(800m, food.GetProperty("totalB").GetDecimal());
        Assert.Equal(300m, food.GetProperty("diferenca").GetDecimal());
        Assert.Equal(60m, food.GetProperty("percentual").GetDecimal());

        var transport = Category(result, "Transporte");
        Assert.Equal(0m, transport.GetProperty("totalB").GetDecimal());
        Assert.Equal(-100m, transport.GetProperty("percentual").GetDecimal());

        Assert.Equal(0m, Category(result, "Moradia").GetProperty("diferenca").GetDecimal());
    }

    [Fact]
    public async Task ExecuteAsync_ShouldMatchCategorySummaryOfEachPeriod()
    {
        // Arrange
        var summary = new CategorySummaryTool(_scenario.CreateUnitOfWork(), Time, new CategorySummaryToolValidator());
        var october = ParseContent(await summary.ExecuteAsync(Context, Args(October), CancellationToken.None));
        var november = ParseContent(await summary.ExecuteAsync(Context, Args(November), CancellationToken.None));

        // Act
        var content = ParseContent(await RunAsync(new { periodoA = October, periodoB = November }));

        // Assert: mesmos números de resumo_por_categoria
        Assert.Equal(october.GetProperty("total").GetDecimal(), content.GetProperty("periodoA").GetProperty("total").GetDecimal());
        Assert.Equal(november.GetProperty("total").GetDecimal(), content.GetProperty("periodoB").GetProperty("total").GetDecimal());
    }

    [Fact]
    public async Task ExecuteAsync_WithCategory_ShouldCompareOnlyThatCategory()
    {
        // Act
        var result = await RunAsync(new { periodoA = October, periodoB = November, categoria = "alimentacao" });

        // Assert
        var content = ParseContent(result);
        Assert.Equal("Alimentação", content.GetProperty("categoriaFiltrada").GetString());
        Assert.Equal(500m, content.GetProperty("periodoA").GetProperty("total").GetDecimal());
        Assert.Equal(800m, content.GetProperty("periodoB").GetProperty("total").GetDecimal());
        Assert.False(content.TryGetProperty("categorias", out _));
        var row = Assert.Single(result.Display!.Rows);
        Assert.Equal("Total", row["category"]);
        Assert.Equal("food", result.Source!.CategoryId);
        Assert.Equal(2, result.Source.ItemCount);
    }

    [Fact]
    public async Task ExecuteAsync_ForIncome_ShouldCompareIncome()
    {
        // Act
        var content = ParseContent(await RunAsync(new { periodoA = October, periodoB = November, movimento = "receita" }));

        // Assert
        Assert.Equal(5000m, content.GetProperty("periodoA").GetProperty("total").GetDecimal());
        Assert.Equal(5500m, content.GetProperty("periodoB").GetProperty("total").GetDecimal());
        Assert.Equal(10m, content.GetProperty("percentual").GetDecimal());
    }

    [Fact]
    public async Task ExecuteAsync_WhenPeriodAHasNoValues_ShouldReturnNullPercentage()
    {
        // Act
        var content = ParseContent(await RunAsync(new
        {
            periodoA = new { dataInicio = "2026-08-01", dataFim = "2026-08-31" },
            periodoB = November
        }));

        // Assert
        Assert.Equal(0m, content.GetProperty("periodoA").GetProperty("total").GetDecimal());
        Assert.Equal(1800m, content.GetProperty("diferenca").GetDecimal());
        Assert.False(content.TryGetProperty("percentual", out _));
        Assert.True(content.TryGetProperty("observacao", out _));
    }

    [Fact]
    public async Task ExecuteAsync_ShouldBuildDisplayWithTotalRowAndPeriodLabels()
    {
        // Act
        var result = await RunAsync(new { periodoA = October, periodoB = November, tipo = "conta" });

        // Assert
        var display = result.Display!;
        Assert.Equal("Despesas: outubro de 2026 × novembro de 2026", display.Title);
        Assert.Equal("outubro de 2026", display.Columns[1].Label);
        Assert.Equal("Total", display.Rows[0]["category"]);
        Assert.Equal("1500.00", display.Rows[0]["periodA"]);
        Assert.Equal("bank", result.Source!.Tab);
        Assert.Equal("Expense", result.Source.TransactionType);
        Assert.Null(result.Source.StartDate);
    }

    [Fact]
    public async Task ExecuteAsync_WithUnknownCategory_ShouldReturnNotFoundWithUserCategories()
    {
        // Act
        var result = await RunAsync(new { periodoA = October, periodoB = November, categoria = "Viagem" });

        // Assert
        Assert.True(result.IsError);
        Assert.Equal(AssistantToolErrorCodes.NotFound, result.ErrorCode);
        Assert.Contains("Alimentação", result.ModelContent);
    }

    [Theory]
    [InlineData("""{"periodoB":{"dataInicio":"2026-11-01","dataFim":"2026-11-30"}}""", "Informe periodoA")]
    [InlineData("""{"periodoA":{"dataInicio":"2026-10-01","dataFim":"2026-10-31"},"periodoB":{"dataInicio":"2026/11/01","dataFim":"2026-11-30"}}""", "periodoB: dataInicio inválida")]
    [InlineData("""{"periodoA":{"dataInicio":"2024-01-01","dataFim":"2026-10-31"},"periodoB":{"dataInicio":"2026-11-01","dataFim":"2026-11-30"}}""", "periodoA: O período deve ter no máximo 24 meses")]
    [InlineData("""{"periodoA":{"dataInicio":"2026-10-31","dataFim":"2026-10-01"},"periodoB":{"dataInicio":"2026-11-01","dataFim":"2026-11-30"}}""", "periodoA: dataFim deve ser igual ou posterior")]
    [InlineData("""{"periodoA":{"dataInicio":"2026-10-01","dataFim":"2026-10-31"},"periodoB":{"dataInicio":"2026-11-01","dataFim":"2026-11-30"},"tipo":"pix"}""", "tipo deve ser")]
    [InlineData("""{"periodoA":"outubro","periodoB":"novembro"}""", "formato inválido")]
    public async Task ExecuteAsync_WithInvalidArguments_ShouldReturnErrorToModel(string json, string expected)
    {
        // Act
        var result = await new ComparePeriodsTool(_scenario.CreateUnitOfWork(), Time, new ComparePeriodsToolValidator())
            .ExecuteAsync(Context, Args(json), CancellationToken.None);

        // Assert
        Assert.True(result.IsError);
        Assert.Equal(AssistantToolErrorCodes.InvalidArguments, result.ErrorCode);
        Assert.Contains(expected, result.ModelContent);
    }

    [Fact]
    public async Task ExecuteAsync_ShouldIgnoreOtherUsersData()
    {
        // Arrange: outro usuário com a mesma categoria por nome e gastos nos dois meses
        _scenario.AddAccount(OtherUserId, "acc-b", "Conta B");
        _scenario.AddCategory(OtherUserId, "food-b", "Alimentação");
        _scenario.AddCategory(OtherUserId, "secret-b", "Segredo");
        _scenario.AddTransaction(OtherUserId, "acc-b", new DateTime(2026, 10, 5), 9999m, categoryId: "food-b");
        _scenario.AddTransaction(OtherUserId, "acc-b", new DateTime(2026, 11, 5), 9999m, categoryId: "food-b");

        // Act
        var all = ParseContent(await RunAsync(new { periodoA = October, periodoB = November }));
        var foreignCategory = await RunAsync(new { periodoA = October, periodoB = November, categoria = "secret-b" });

        // Assert
        Assert.Equal(1600m, all.GetProperty("periodoA").GetProperty("total").GetDecimal());
        Assert.Equal(1800m, all.GetProperty("periodoB").GetProperty("total").GetDecimal());
        Assert.True(foreignCategory.IsError);
        Assert.Equal(AssistantToolErrorCodes.NotFound, foreignCategory.ErrorCode);
    }

    [Fact]
    public void GetStatusLabel_ShouldNameBothPeriods()
    {
        // Act
        var label = new ComparePeriodsTool(_scenario.CreateUnitOfWork(), Time, new ComparePeriodsToolValidator())
            .GetStatusLabel(Args(new { periodoA = October, periodoB = November }));

        // Assert
        Assert.Equal("Comparando seus gastos de outubro de 2026 e novembro de 2026...", label);
    }
}
