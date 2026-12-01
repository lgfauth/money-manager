using System.Text.Json;
using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.DTOs.Response;
using MoneyManager.Application.Services;
using MoneyManager.Application.Services.Assistant;
using MoneyManager.Application.Services.Assistant.Tools;
using MoneyManager.Application.Validators;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using Xunit;
using static MoneyManager.Tests.Application.Services.Assistant.AssistantToolScenario;

namespace MoneyManager.Tests.Application.Services.Assistant;

public class CategorySummaryToolTests
{
    private static readonly ToolContext Context = new(UserId);

    private readonly AssistantToolScenario _scenario = new();

    public CategorySummaryToolTests()
    {
        _scenario.AddAccount(UserId, "acc-a", "Conta");
        _scenario.AddAccount(UserId, "acc-usd", "Conta EUA", currency: "USD");
        _scenario.AddCard(UserId, "card-a", "Visa");
        _scenario.AddCategory(UserId, "food", "Alimentação");
        _scenario.AddCategory(UserId, "transport", "Transporte");
        _scenario.AddCategory(UserId, "home", "Moradia");
        _scenario.AddCategory(UserId, "salary", "Salário", CategoryType.Income);
        _scenario.AddCategory(UserId, "extra", "Extra", CategoryType.Income);
    }

    private CategorySummaryTool CreateTool()
        => new(_scenario.CreateUnitOfWork(), Time, new CategorySummaryToolValidator());

    private Task<AssistantToolResult> RunAsync(object arguments)
        => CreateTool().ExecuteAsync(Context, Args(arguments), CancellationToken.None);

    private static List<JsonElement> Categories(AssistantToolResult result)
        => ParseContent(result).GetProperty("categorias").EnumerateArray().ToList();

    /// <summary>Mistura que exercita as regras do relatório: parcelas, transferências, fatura, cancelada, moeda e categoria apagada.</summary>
    private void AddReportScenario()
    {
        _scenario.AddTransaction(UserId, "acc-a", new DateTime(2025, 3, 5), 5000m, TransactionType.Income, "salary");
        _scenario.AddTransaction(UserId, "acc-a", new DateTime(2025, 3, 20), 350.50m, TransactionType.Income, "extra");
        _scenario.AddTransaction(UserId, "acc-a", new DateTime(2025, 3, 6), 1500m, categoryId: "home");
        _scenario.AddTransaction(UserId, "acc-a", new DateTime(2025, 3, 7), 210.35m, categoryId: "food");
        _scenario.AddTransaction(UserId, "acc-a", new DateTime(2025, 3, 8), 42.10m, categoryId: "transport");
        _scenario.AddTransaction(UserId, "acc-a", new DateTime(2025, 3, 9), 19.90m);
        _scenario.AddTransaction(UserId, "acc-a", new DateTime(2025, 3, 10), 80m, categoryId: "categoria-apagada-sem-documento");
        _scenario.AddTransaction(UserId, "acc-a", new DateTime(2025, 3, 11), 1000m, TransactionType.Transfer);
        _scenario.AddTransaction(UserId, "acc-a", new DateTime(2025, 3, 12), 700m, categoryId: "food").OpenBankingCategoryId = "04020000";
        _scenario.AddTransaction(UserId, "acc-a", new DateTime(2025, 3, 13), 300m, categoryId: "food").Status = TransactionStatus.Cancelled;
        _scenario.AddTransaction(UserId, "acc-usd", new DateTime(2025, 3, 14), 99m, categoryId: "food").Currency = "USD";
        var payment = _scenario.AddTransaction(UserId, "acc-a", new DateTime(2025, 3, 15), 640m, categoryId: "home");
        _scenario.Invoices.Add(new CreditCardInvoice
        {
            Id = "inv-paid", UserId = UserId, CreditCardId = "card-a", PaymentTransactionId = payment.Id, Status = InvoiceStatus.Paid
        });
        _scenario.AddCardPurchase(UserId, "card-a", new DateTime(2025, 1, 20), 120m, "home", "Geladeira", installments: 5);
        _scenario.AddCardPurchase(UserId, "card-a", new DateTime(2025, 3, 3), 64.75m, "food", "Restaurante");
        _scenario.AddCardPurchase(UserId, "card-a", new DateTime(2025, 3, 25), 33.33m, "transport", "Uber");
        // Fora do período
        _scenario.AddTransaction(UserId, "acc-a", new DateTime(2025, 4, 1), 77m, categoryId: "food");
        _scenario.AddCardPurchase(UserId, "card-a", new DateTime(2025, 2, 27), 15m, "food");
    }

    [Theory]
    [InlineData("2025-03-01", "2025-03-31")]
    [InlineData("2025-03-07", "2025-03-20")]
    [InlineData("2025-01-01", "2025-06-30")]
    public async Task ExecuteAsync_ShouldMatchReportServiceExpensesByCategory(string startDate, string endDate)
    {
        // Arrange
        AddReportScenario();
        var report = await new ReportService(_scenario.CreateUnitOfWork()).GetOverviewAsync(UserId, new ReportOverviewRequestDto
        {
            StartDate = DateTime.Parse(startDate),
            EndDate = DateTime.Parse(endDate),
            Basis = ReportBasis.Accrual
        });

        // Act
        var result = await RunAsync(new { dataInicio = startDate, dataFim = endDate, top = 20 });

        // Assert
        AssertSameAsReport(report.ExpensesByCategory, report.Totals.Expense, result);
    }

    [Fact]
    public async Task ExecuteAsync_WithIncomeDirection_ShouldMatchReportServiceIncomesByCategory()
    {
        // Arrange
        AddReportScenario();
        var report = await new ReportService(_scenario.CreateUnitOfWork()).GetOverviewAsync(UserId, new ReportOverviewRequestDto
        {
            StartDate = new DateTime(2025, 3, 1),
            EndDate = new DateTime(2025, 3, 31),
            Basis = ReportBasis.Accrual
        });

        // Act
        var result = await RunAsync(new { dataInicio = "2025-03-01", dataFim = "2025-03-31", movimento = "receita" });

        // Assert
        AssertSameAsReport(report.IncomesByCategory, report.Totals.Income, result);
        Assert.Equal("receita", ParseContent(result).GetProperty("movimento").GetString());
    }

    private static void AssertSameAsReport(List<ReportCategoryBreakdownDto> expected, decimal expectedTotal, AssistantToolResult result)
    {
        Assert.False(result.IsError);
        Assert.NotEmpty(expected);
        Assert.Equal(expectedTotal, ParseContent(result).GetProperty("total").GetDecimal());

        var actual = Categories(result);
        Assert.Equal(expected.Count, actual.Count);
        for (var index = 0; index < expected.Count; index++)
        {
            Assert.Equal(expected[index].CategoryName, actual[index].GetProperty("categoria").GetString());
            Assert.Equal(expected[index].Total, actual[index].GetProperty("total").GetDecimal());
            Assert.Equal(expected[index].Percentage, actual[index].GetProperty("percentual").GetDecimal());
            Assert.Equal(expected[index].TransactionCount, actual[index].GetProperty("quantidade").GetInt32());
        }
    }

    [Fact]
    public async Task ExecuteAsync_ShouldExcludeTransfersInvoicePaymentsAndOtherCurrencies()
    {
        // Arrange
        AddReportScenario();

        // Act
        var result = await RunAsync(new { dataInicio = "2025-03-01", dataFim = "2025-03-31" });

        // Assert
        var content = ParseContent(result);
        // 1500 + 210,35 + 42,10 + 19,90 + 80 + 120 (parcela 3/5) + 64,75 + 33,33
        Assert.Equal(2070.43m, content.GetProperty("total").GetDecimal());
        Assert.Equal(1, content.GetProperty("lancamentosEmOutrasMoedasIgnorados").GetInt32());
        Assert.Contains(Categories(result), category => category.GetProperty("categoria").GetString() == "Sem categoria"
                                                        && category.GetProperty("total").GetDecimal() == 99.90m);
    }

    [Fact]
    public async Task ExecuteAsync_ShouldGroupCategoriesBeyondTopAsOthers()
    {
        // Arrange
        AddReportScenario();

        // Act
        var result = await RunAsync(new { dataInicio = "2025-03-01", dataFim = "2025-03-31", top = 2 });

        // Assert
        var content = ParseContent(result);
        var categories = Categories(result);
        Assert.Equal(new[] { "Moradia", "Alimentação" }, categories.Select(category => category.GetProperty("categoria").GetString()));
        var others = content.GetProperty("outras");
        Assert.Equal(2, others.GetProperty("quantidadeCategorias").GetInt32());
        // Transporte 75,43 + Sem categoria 99,90
        Assert.Equal(175.33m, others.GetProperty("total").GetDecimal());
        Assert.Equal(2, result.Display!.Rows.Count);
    }

    [Fact]
    public async Task ExecuteAsync_WithCardSource_ShouldSumOnlyCardPurchases()
    {
        // Arrange
        AddReportScenario();

        // Act
        var result = await RunAsync(new { dataInicio = "2025-03-01", dataFim = "2025-03-31", tipo = "cartao" });

        // Assert
        Assert.Equal(218.08m, ParseContent(result).GetProperty("total").GetDecimal());
        Assert.Equal("card", result.Source!.Tab);
        Assert.Equal(3, result.Source.ItemCount);
    }

    [Fact]
    public async Task ExecuteAsync_WithoutData_ShouldReturnZeroWithoutError()
    {
        // Act
        var result = await RunAsync(new { dataInicio = "2025-03-01", dataFim = "2025-03-31" });

        // Assert
        Assert.False(result.IsError);
        Assert.Equal(0m, ParseContent(result).GetProperty("total").GetDecimal());
        Assert.Empty(Categories(result));
        Assert.Empty(result.Display!.Rows);
        Assert.Equal(0, result.Source!.ItemCount);
    }

    [Theory]
    [InlineData("""{"dataInicio":"2023-01-01","dataFim":"2025-12-31"}""", "24 meses")]
    [InlineData("""{"dataInicio":"2025-13-01","dataFim":"2025-12-31"}""", "dataInicio inválida")]
    [InlineData("""{"dataInicio":"2025-01-01","dataFim":"2025-12-31","top":21}""", "top")]
    [InlineData("""{"dataInicio":"2025-01-01","dataFim":"2025-12-31","movimento":"saldo"}""", "movimento")]
    public async Task ExecuteAsync_WithInvalidArguments_ShouldReturnErrorForTheModel(string json, string expectedMessage)
    {
        // Act
        var result = await CreateTool().ExecuteAsync(Context, Args(json), CancellationToken.None);

        // Assert
        Assert.True(result.IsError);
        Assert.Equal(AssistantToolErrorCodes.InvalidArguments, result.ErrorCode);
        Assert.Contains(expectedMessage, ParseContent(result).GetProperty("erro").GetString());
    }

    [Fact]
    public async Task ExecuteAsync_ShouldNeverSumAnotherUsersData()
    {
        // Arrange
        AddReportScenario();
        _scenario.AddAccount(OtherUserId, "acc-b", "Outra");
        _scenario.AddCategory(OtherUserId, "secret", "Categoria do outro");
        _scenario.AddTransaction(OtherUserId, "acc-b", new DateTime(2025, 3, 5), 10000m, categoryId: "secret");

        // Act
        var result = await RunAsync(new { dataInicio = "2025-03-01", dataFim = "2025-03-31" });

        // Assert
        Assert.Equal(2070.43m, ParseContent(result).GetProperty("total").GetDecimal());
        Assert.DoesNotContain("Categoria do outro", result.ModelContent);
    }
}
