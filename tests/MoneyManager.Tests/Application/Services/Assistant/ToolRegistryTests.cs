using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using MoneyManager.Application.Services.Assistant;
using MoneyManager.Application.Services.Assistant.Tools;
using MoneyManager.Application.Validators;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;
using static MoneyManager.Tests.Application.Services.Assistant.AssistantToolScenario;

namespace MoneyManager.Tests.Application.Services.Assistant;

public class ToolRegistryTests
{
    private static readonly ToolContext Context = new(UserId);

    private static IReadOnlyList<IAssistantTool> CreateRealTools()
    {
        var unitOfWork = new AssistantToolScenario().CreateUnitOfWork();
        return
        [
            new SearchTransactionsTool(unitOfWork, Time, new SearchTransactionsToolValidator()),
            new CategorySummaryTool(unitOfWork, Time, new CategorySummaryToolValidator()),
            new AccountBalancesTool(unitOfWork),
            new ComparePeriodsTool(unitOfWork, Time, new ComparePeriodsToolValidator()),
            new CardInvoiceTool(unitOfWork, Time, new CardInvoiceToolValidator()),
            new ListCategoriesTool(unitOfWork),
            new DetectRecurrencesTool(unitOfWork, Time, new DetectRecurrencesToolValidator())
        ];
    }

    private static ToolRegistry CreateRegistry(IEnumerable<IAssistantTool> tools)
        => new(tools, NullLogger<ToolRegistry>.Instance);

    private static IAssistantTool FakeTool(string name)
    {
        var tool = Substitute.For<IAssistantTool>();
        tool.Name.Returns(name);
        tool.Description.Returns($"Descrição de {name}");
        tool.InputSchema.Returns(Args("""{"type":"object","properties":{}}"""));
        return tool;
    }

    [Fact]
    public void GetDefinitions_ShouldListToolsInStableAlphabeticalOrder()
    {
        // Act
        var definitions = CreateRegistry(CreateRealTools()).GetDefinitions();

        // Assert
        Assert.Equal(
            new[]
            {
                "buscar_transacoes", "comparar_periodos", "detectar_recorrencias", "fatura_cartao",
                "listar_categorias", "resumo_por_categoria", "saldo_contas"
            },
            definitions.Select(definition => definition.Name));
        Assert.All(definitions, definition => Assert.False(string.IsNullOrWhiteSpace(definition.Description)));
    }

    [Fact]
    public void GetDefinitions_SchemasShouldBeClosedObjectsWithoutUserId()
    {
        // Act
        var definitions = CreateRegistry(CreateRealTools()).GetDefinitions();

        // Assert
        Assert.All(definitions, definition =>
        {
            var schema = definition.InputSchema;
            Assert.Equal("object", schema.GetProperty("type").GetString());
            Assert.False(schema.GetProperty("additionalProperties").GetBoolean());
            Assert.DoesNotContain("userid", schema.GetRawText().ToLowerInvariant());

            // Todo campo obrigatório existe nas propriedades
            if (schema.TryGetProperty("required", out var required))
            {
                var properties = schema.GetProperty("properties");
                Assert.All(required.EnumerateArray(), field => Assert.True(properties.TryGetProperty(field.GetString()!, out _)));
            }
        });
    }

    [Fact]
    public void Constructor_WithDuplicatedToolName_ShouldThrow()
    {
        // Act & Assert
        Assert.Throws<InvalidOperationException>(() => CreateRegistry([FakeTool("x"), FakeTool("x")]));
    }

    [Fact]
    public async Task ExecuteAsync_ShouldDelegateToTheNamedTool()
    {
        // Arrange
        var tool = FakeTool("minha_ferramenta");
        var expected = AssistantToolResult.Success("{\"ok\":true}", "ok");
        tool.ExecuteAsync(Context, Arg.Any<JsonElement>(), Arg.Any<CancellationToken>()).Returns(expected);

        // Act
        var result = await CreateRegistry([tool]).ExecuteAsync("minha_ferramenta", Context, Args("{}"), CancellationToken.None);

        // Assert
        Assert.Same(expected, result);
    }

    [Fact]
    public async Task ExecuteAsync_WithUnknownTool_ShouldReturnErrorListingAvailableTools()
    {
        // Act
        var result = await CreateRegistry(CreateRealTools()).ExecuteAsync("apagar_tudo", Context, Args("{}"), CancellationToken.None);

        // Assert
        Assert.True(result.IsError);
        Assert.Equal(AssistantToolErrorCodes.UnknownTool, result.ErrorCode);
        Assert.Contains("buscar_transacoes", result.ModelContent);
    }

    [Fact]
    public async Task ExecuteAsync_WhenToolThrows_ShouldReturnErrorInsteadOfThrowing()
    {
        // Arrange
        var tool = FakeTool("quebrada");
        tool.ExecuteAsync(Arg.Any<ToolContext>(), Arg.Any<JsonElement>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new TimeoutException("Mongo indisponível"));

        // Act
        var result = await CreateRegistry([tool]).ExecuteAsync("quebrada", Context, Args("{}"), CancellationToken.None);

        // Assert
        Assert.True(result.IsError);
        Assert.Equal(AssistantToolErrorCodes.ToolFailed, result.ErrorCode);
        Assert.DoesNotContain("Mongo", result.ModelContent);
    }

    [Fact]
    public async Task ExecuteAsync_WhenCancelled_ShouldPropagateCancellation()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var tool = FakeTool("lenta");
        tool.ExecuteAsync(Arg.Any<ToolContext>(), Arg.Any<JsonElement>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new OperationCanceledException(cancellation.Token));

        // Act & Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => CreateRegistry([tool]).ExecuteAsync("lenta", Context, Args("{}"), cancellation.Token));
    }

    [Fact]
    public void GetStatusLabel_ShouldUseToolLabelOrGenericOne()
    {
        // Arrange
        var registry = CreateRegistry(CreateRealTools());

        // Act
        var known = registry.GetStatusLabel("saldo_contas", Args("{}"));
        var unknown = registry.GetStatusLabel("inexistente", Args("{}"));

        // Assert
        Assert.Equal("Consultando o saldo das suas contas...", known);
        Assert.Equal("Consultando seus dados...", unknown);
    }
}
