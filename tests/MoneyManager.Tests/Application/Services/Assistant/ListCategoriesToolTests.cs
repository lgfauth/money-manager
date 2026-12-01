using MoneyManager.Application.Services.Assistant;
using MoneyManager.Application.Services.Assistant.Tools;
using MoneyManager.Domain.Enums;
using Xunit;
using static MoneyManager.Tests.Application.Services.Assistant.AssistantToolScenario;

namespace MoneyManager.Tests.Application.Services.Assistant;

public class ListCategoriesToolTests
{
    private static readonly ToolContext Context = new(UserId);

    private readonly AssistantToolScenario _scenario = new();

    private Task<AssistantToolResult> RunAsync(string json = "{}")
        => new ListCategoriesTool(_scenario.CreateUnitOfWork()).ExecuteAsync(Context, Args(json), CancellationToken.None);

    [Fact]
    public async Task ExecuteAsync_ShouldListOnlyActiveCategoriesOfUserExpensesFirst()
    {
        // Arrange
        _scenario.AddCategory(UserId, "salary", "Salário", CategoryType.Income);
        _scenario.AddCategory(UserId, "transport", "Transporte");
        _scenario.AddCategory(UserId, "food", "Alimentação");
        _scenario.AddCategory(UserId, "old", "Antiga").IsDeleted = true;
        _scenario.AddCategory(OtherUserId, "secret", "Categoria do outro");

        // Act
        var result = await RunAsync();

        // Assert
        Assert.False(result.IsError);
        var content = ParseContent(result);
        Assert.Equal(3, content.GetProperty("quantidade").GetInt32());
        var categories = content.GetProperty("categorias").EnumerateArray().ToList();
        Assert.Equal(["Alimentação", "Transporte", "Salário"], categories.Select(c => c.GetProperty("nome").GetString()));
        Assert.Equal("food", categories[0].GetProperty("id").GetString());
        Assert.Equal("despesa", categories[0].GetProperty("tipo").GetString());
        Assert.Equal("receita", categories[2].GetProperty("tipo").GetString());
        Assert.DoesNotContain("Antiga", result.ModelContent);
        Assert.DoesNotContain("Categoria do outro", result.ModelContent);

        Assert.Equal(3, result.Display!.Rows.Count);
        Assert.Equal("3 categorias (2 de despesa, 1 de receita)", result.Summary);
        Assert.Null(result.Source);
    }

    [Fact]
    public async Task ExecuteAsync_ShouldLimitDisplayToTenRows()
    {
        // Arrange
        for (var i = 0; i < 14; i++)
            _scenario.AddCategory(UserId, $"c{i:00}", $"Categoria {i:00}");

        // Act
        var result = await RunAsync();

        // Assert
        Assert.Equal(14, ParseContent(result).GetProperty("quantidade").GetInt32());
        Assert.Equal(AssistantToolLimits.MaxDisplayRows, result.Display!.Rows.Count);
    }

    [Fact]
    public async Task ExecuteAsync_WithoutCategories_ShouldReturnEmptyList()
    {
        // Act
        var result = await RunAsync();

        // Assert
        Assert.False(result.IsError);
        Assert.Equal(0, ParseContent(result).GetProperty("quantidade").GetInt32());
        Assert.Null(result.Display);
    }

    [Fact]
    public async Task ExecuteAsync_WithArgumentThatIsNotObject_ShouldReturnErrorToModel()
    {
        // Act
        var result = await RunAsync("[1]");

        // Assert
        Assert.True(result.IsError);
        Assert.Equal(AssistantToolErrorCodes.InvalidArguments, result.ErrorCode);
    }
}
