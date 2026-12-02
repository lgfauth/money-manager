using System.Text.Json;
using MoneyManager.Application.Services.Assistant;
using MoneyManager.Application.Services.Assistant.Tools;
using MoneyManager.Application.Validators;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using NSubstitute;
using Xunit;
using static MoneyManager.Tests.Application.Services.Assistant.AssistantToolScenario;

namespace MoneyManager.Tests.Application.Services.Assistant;

public class SearchTransactionsToolTests
{
    private static readonly ToolContext Context = new(UserId);

    private readonly AssistantToolScenario _scenario = new();

    public SearchTransactionsToolTests()
    {
        _scenario.AddAccount(UserId, "acc-a", "Nubank Conta");
        _scenario.AddCard(UserId, "card-a", "Visa");
        _scenario.AddCategory(UserId, "food", "Alimentação");
        _scenario.AddCategory(UserId, "transport", "Transporte");
        _scenario.AddCategory(UserId, "salary", "Salário", CategoryType.Income);
    }

    private SearchTransactionsTool CreateTool()
        => new(_scenario.CreateUnitOfWork(), Time, new SearchTransactionsToolValidator());

    private Task<AssistantToolResult> RunAsync(object arguments, ToolContext? context = null)
        => CreateTool().ExecuteAsync(context ?? Context, Args(arguments), CancellationToken.None);

    private static List<JsonElement> Items(AssistantToolResult result)
        => ParseContent(result).GetProperty("itens").EnumerateArray().ToList();

    [Fact]
    public async Task ExecuteAsync_ShouldJoinAccountAndCardEntriesAndTotalEverythingFound()
    {
        // Arrange
        _scenario.AddTransaction(UserId, "acc-a", new DateTime(2026, 10, 5), 5000m, TransactionType.Income, "salary", "Salário ACME");
        var groceries = _scenario.AddTransaction(UserId, "acc-a", new DateTime(2026, 10, 6), 120m, categoryId: "food", description: "Mercado Bom Preço");
        var purchase = _scenario.AddCardPurchase(UserId, "card-a", new DateTime(2026, 10, 7), 45.90m, "food", "IFOOD *Restaurante");
        // Fora do período
        _scenario.AddTransaction(UserId, "acc-a", new DateTime(2026, 9, 30), 999m, categoryId: "food");

        // Act
        var result = await RunAsync(new { dataInicio = "2026-10-01", dataFim = "2026-10-31" });

        // Assert
        Assert.False(result.IsError);
        var content = ParseContent(result);
        Assert.Equal(3, content.GetProperty("quantidadeEncontrada").GetInt32());
        Assert.Equal(165.90m, content.GetProperty("totalDespesas").GetDecimal());
        Assert.Equal(5000m, content.GetProperty("totalReceitas").GetDecimal());
        Assert.Equal("BRL", content.GetProperty("moeda").GetString());

        var card = Items(result).Single(item => item.GetProperty("origem").GetString() == "Cartão Visa");
        Assert.Equal("Alimentação", card.GetProperty("categoria").GetString());
        Assert.Equal("despesa", card.GetProperty("movimento").GetString());
        Assert.Equal("2026-10-07", card.GetProperty("data").GetString());

        // O id de cada item é o que propor_recategorizacao recebe
        Assert.Equal(purchase[0].Id, card.GetProperty("id").GetString());
        Assert.Contains(Items(result), item => item.GetProperty("id").GetString() == groceries.Id);
    }

    [Fact]
    public async Task ExecuteAsync_ShouldExcludeTransfersInvoicePaymentsAndCancelledTransactions()
    {
        // Arrange
        _scenario.AddTransaction(UserId, "acc-a", new DateTime(2026, 10, 6), 100m, categoryId: "food");
        _scenario.AddTransaction(UserId, "acc-a", new DateTime(2026, 10, 7), 1000m, TransactionType.Transfer);
        _scenario.AddTransaction(UserId, "acc-a", new DateTime(2026, 10, 8), 700m).OpenBankingCategoryId = "04020000";
        _scenario.AddTransaction(UserId, "acc-a", new DateTime(2026, 10, 9), 300m).Status = TransactionStatus.Cancelled;
        var payment = _scenario.AddTransaction(UserId, "acc-a", new DateTime(2026, 10, 10), 450m, description: "Pagamento fatura");
        _scenario.Invoices.Add(new CreditCardInvoice { UserId = UserId, CreditCardId = "card-a", PaymentTransactionId = payment.Id });

        // Act
        var result = await RunAsync(new { dataInicio = "2026-10-01", dataFim = "2026-10-31" });

        // Assert
        var content = ParseContent(result);
        Assert.Equal(1, content.GetProperty("quantidadeEncontrada").GetInt32());
        Assert.Equal(100m, content.GetProperty("totalDespesas").GetDecimal());
    }

    [Fact]
    public async Task ExecuteAsync_ShouldCountInstallmentsInTheirOwnMonth()
    {
        // Arrange: 3x de 100 comprado em setembro; a parcela 2/3 cai em outubro
        _scenario.AddCardPurchase(UserId, "card-a", new DateTime(2026, 9, 15), 100m, "food", "Loja Parcelada", installments: 3);

        // Act
        var result = await RunAsync(new { dataInicio = "2026-10-01", dataFim = "2026-10-31" });

        // Assert
        var item = Assert.Single(Items(result));
        Assert.Equal("2/3", item.GetProperty("parcela").GetString());
        Assert.Equal(100m, item.GetProperty("valor").GetDecimal());
        Assert.Equal("2026-10-15", item.GetProperty("data").GetString());
    }

    [Fact]
    public async Task ExecuteAsync_ShouldApplyCategoryTextSourceAndDirectionFilters()
    {
        // Arrange
        _scenario.AddTransaction(UserId, "acc-a", new DateTime(2026, 10, 2), 30m, categoryId: "transport", description: "UBER *TRIP");
        _scenario.AddCardPurchase(UserId, "card-a", new DateTime(2026, 10, 3), 25m, "transport", "Uber Trip");
        _scenario.AddCardPurchase(UserId, "card-a", new DateTime(2026, 10, 4), 80m, "food", "Restaurante");
        _scenario.AddTransaction(UserId, "acc-a", new DateTime(2026, 10, 5), 5000m, TransactionType.Income, "salary");

        // Act
        var byCategory = await RunAsync(new { dataInicio = "2026-10-01", dataFim = "2026-10-31", categoria = "transporte" });
        var byText = await RunAsync(new { dataInicio = "2026-10-01", dataFim = "2026-10-31", texto = "úber" });
        var byCard = await RunAsync(new { dataInicio = "2026-10-01", dataFim = "2026-10-31", texto = "uber", tipo = "cartao" });
        var incomes = await RunAsync(new { dataInicio = "2026-10-01", dataFim = "2026-10-31", movimento = "receita" });

        // Assert
        Assert.Equal(55m, ParseContent(byCategory).GetProperty("totalDespesas").GetDecimal());
        Assert.Equal("transport", byCategory.Source!.CategoryId);
        Assert.Equal(2, ParseContent(byText).GetProperty("quantidadeEncontrada").GetInt32());
        Assert.True(byText.Source!.HasTextFilter);
        var cardItem = Assert.Single(Items(byCard));
        Assert.Equal(25m, cardItem.GetProperty("valor").GetDecimal());
        Assert.Equal("card", byCard.Source!.Tab);
        Assert.Equal(5000m, ParseContent(incomes).GetProperty("totalReceitas").GetDecimal());
        Assert.Equal(0m, ParseContent(incomes).GetProperty("totalDespesas").GetDecimal());
    }

    [Fact]
    public async Task ExecuteAsync_ShouldSortByValueAndLimitItemsButKeepTotals()
    {
        // Arrange
        foreach (var amount in new[] { 10m, 50m, 30m, 20m, 40m })
            _scenario.AddTransaction(UserId, "acc-a", new DateTime(2026, 10, 10), amount, categoryId: "food");

        // Act
        var result = await RunAsync(new { dataInicio = "2026-10-01", dataFim = "2026-10-31", ordenarPor = "valor_desc", limite = 2 });

        // Assert
        var content = ParseContent(result);
        Assert.Equal(new[] { 50m, 40m }, Items(result).Select(item => item.GetProperty("valor").GetDecimal()));
        Assert.Equal(150m, content.GetProperty("totalDespesas").GetDecimal());
        Assert.Equal(5, content.GetProperty("quantidadeEncontrada").GetInt32());
        Assert.Equal(3, content.GetProperty("itensNaoListados").GetInt32());
        Assert.Equal(5, result.Source!.ItemCount);
    }

    [Fact]
    public async Task ExecuteAsync_ShouldNeverListMoreThanFiftyItemsAndLimitTableToTenRows()
    {
        // Arrange
        for (var day = 0; day < 60; day++)
            _scenario.AddTransaction(UserId, "acc-a", new DateTime(2026, 6, 1).AddDays(day), 1m, categoryId: "food");

        // Act
        var result = await RunAsync(new { dataInicio = "2026-06-01", dataFim = "2026-08-31", limite = 50 });

        // Assert
        Assert.Equal(50, Items(result).Count);
        Assert.Equal(60, ParseContent(result).GetProperty("quantidadeEncontrada").GetInt32());
        Assert.Equal(AssistantToolLimits.MaxDisplayRows, result.Display!.Rows.Count);
        Assert.Same(result.Source, result.Display.Source);
    }

    [Fact]
    public async Task ExecuteAsync_ShouldQueryWithOneDayMarginAndCutPeriodInMemory()
    {
        // Arrange: o driver do Mongo converte data sem fuso pelo fuso da máquina; a consulta começa um
        // dia antes para não perder compras gravadas à meia-noite UTC do primeiro dia
        var unitOfWork = _scenario.CreateUnitOfWork();
        _scenario.AddCardPurchase(UserId, "card-a", new DateTime(2026, 10, 31), 70m, "food", "Véspera");
        _scenario.AddCardPurchase(UserId, "card-a", new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc), 9m, "food", "Primeiro dia");
        var tool = new SearchTransactionsTool(unitOfWork, Time, new SearchTransactionsToolValidator());

        // Act
        var result = await tool.ExecuteAsync(Context, Args(new { dataInicio = "2026-11-01", dataFim = "2026-11-30" }), CancellationToken.None);

        // Assert
        await unitOfWork.Transactions.Received(1).GetByUserFromDateAsync(UserId, new DateTime(2026, 10, 31));
        await unitOfWork.CreditCardTransactions.Received(1).GetByUserFromPurchaseDateAsync(
            UserId, new DateTime(2026, 10, 31), new DateTime(2022, 10, 31));
        Assert.Equal("Primeiro dia", Assert.Single(Items(result)).GetProperty("descricao").GetString());
    }

    [Fact]
    public async Task ExecuteAsync_ShouldEndPeriodTodayInBrazil()
    {
        // Arrange: hoje é 01/12/2026; a parcela de 15/12 ainda não conta
        _scenario.AddCardPurchase(UserId, "card-a", new DateTime(2026, 11, 15), 100m, "food", installments: 2);

        // Act
        var result = await RunAsync(new { dataInicio = "2026-12-01", dataFim = "2026-12-31" });

        // Assert
        var period = ParseContent(result).GetProperty("periodo");
        Assert.Equal("2026-12-01", period.GetProperty("fim").GetString());
        Assert.Equal(0, ParseContent(result).GetProperty("quantidadeEncontrada").GetInt32());
        Assert.Equal(new DateTime(2026, 12, 1), result.Source!.EndDate);
    }

    [Theory]
    [InlineData("""{"dataInicio":"2024-01-01","dataFim":"2026-01-01"}""", "24 meses")]
    [InlineData("""{"dataInicio":"01/10/2026","dataFim":"2026-10-31"}""", "dataInicio inválida")]
    [InlineData("""{"dataInicio":"2026-10-01"}""", "Informe dataFim")]
    [InlineData("""{"dataInicio":"2026-10-31","dataFim":"2026-10-01"}""", "posterior")]
    [InlineData("""{"dataInicio":"2026-10-01","dataFim":"2026-10-31","limite":51}""", "limite")]
    [InlineData("""{"dataInicio":"2026-10-01","dataFim":"2026-10-31","limite":0}""", "limite")]
    [InlineData("""{"dataInicio":"2026-10-01","dataFim":"2026-10-31","tipo":"pix"}""", "tipo")]
    [InlineData("""{"dataInicio":"2026-10-01","dataFim":"2026-10-31","ordenarPor":"aleatorio"}""", "ordenarPor")]
    [InlineData("""{"dataInicio":"2026-10-01","dataFim":"2026-10-31","limite":"muitos"}""", "formato inválido")]
    [InlineData("""{"dataInicio":20261001,"dataFim":"2026-10-31"}""", "formato inválido")]
    public async Task ExecuteAsync_WithInvalidArguments_ShouldReturnErrorForTheModelWithoutThrowing(string json, string expectedMessage)
    {
        // Act
        var result = await CreateTool().ExecuteAsync(Context, Args(json), CancellationToken.None);

        // Assert
        Assert.True(result.IsError);
        Assert.Equal(AssistantToolErrorCodes.InvalidArguments, result.ErrorCode);
        Assert.Contains(expectedMessage, ParseContent(result).GetProperty("erro").GetString());
        Assert.Null(result.Display);
    }

    [Fact]
    public async Task ExecuteAsync_WithExactlyTwentyFourMonths_ShouldBeAccepted()
    {
        // Act
        var result = await RunAsync(new { dataInicio = "2024-12-01", dataFim = "2026-11-30" });

        // Assert
        Assert.False(result.IsError);
    }

    [Fact]
    public async Task ExecuteAsync_WithUnknownCategory_ShouldReturnErrorListingUserCategories()
    {
        // Act
        var result = await RunAsync(new { dataInicio = "2026-10-01", dataFim = "2026-10-31", categoria = "Viagem" });

        // Assert
        Assert.True(result.IsError);
        Assert.Equal(AssistantToolErrorCodes.NotFound, result.ErrorCode);
        var message = ParseContent(result).GetProperty("erro").GetString();
        Assert.Contains("Alimentação", message);
        Assert.Contains("Transporte", message);
    }

    [Fact]
    public async Task ExecuteAsync_ShouldNeverReturnAnotherUsersData()
    {
        // Arrange
        _scenario.AddAccount(OtherUserId, "acc-b", "Conta do outro");
        _scenario.AddCard(OtherUserId, "card-b", "Cartão do outro");
        _scenario.AddCategory(OtherUserId, "secret", "Categoria do outro");
        _scenario.AddTransaction(OtherUserId, "acc-b", new DateTime(2026, 10, 5), 777m, categoryId: "secret", description: "Segredo");
        _scenario.AddCardPurchase(OtherUserId, "card-b", new DateTime(2026, 10, 5), 888m, "secret", "Segredo cartão");
        // Transação "do outro" gravada na conta do usuário A não pode aparecer pelo id da conta
        _scenario.AddTransaction(OtherUserId, "acc-a", new DateTime(2026, 10, 6), 999m, description: "Segredo cruzado");
        _scenario.AddTransaction(UserId, "acc-a", new DateTime(2026, 10, 7), 10m, categoryId: "food", description: "Meu");

        // Act
        var all = await RunAsync(new { dataInicio = "2026-10-01", dataFim = "2026-10-31" });
        var byOtherCategoryId = await RunAsync(new { dataInicio = "2026-10-01", dataFim = "2026-10-31", categoria = "secret" });
        var byOtherCategoryName = await RunAsync(new { dataInicio = "2026-10-01", dataFim = "2026-10-31", categoria = "Categoria do outro" });
        // O schema não tem userId; se o modelo mandar, é ignorado
        var withUserIdArgument = await RunAsync(new { dataInicio = "2026-10-01", dataFim = "2026-10-31", userId = OtherUserId });

        // Assert
        Assert.Equal("Meu", Assert.Single(Items(all)).GetProperty("descricao").GetString());
        Assert.DoesNotContain("Segredo", all.ModelContent);
        Assert.True(byOtherCategoryId.IsError);
        Assert.DoesNotContain("Categoria do outro", byOtherCategoryId.ModelContent);
        Assert.Equal(AssistantToolErrorCodes.NotFound, byOtherCategoryName.ErrorCode);
        Assert.Equal("Meu", Assert.Single(Items(withUserIdArgument)).GetProperty("descricao").GetString());
    }

    [Fact]
    public async Task ExecuteAsync_ShouldTruncateLongDescriptions()
    {
        // Arrange
        _scenario.AddTransaction(UserId, "acc-a", new DateTime(2026, 10, 5), 10m, description: new string('x', 300));

        // Act
        var result = await RunAsync(new { dataInicio = "2026-10-01", dataFim = "2026-10-31" });

        // Assert
        var description = Assert.Single(Items(result)).GetProperty("descricao").GetString()!;
        Assert.True(description.Length <= AssistantToolLimits.MaxDescriptionLength + 1);
    }

    [Fact]
    public void GetStatusLabel_ShouldDescribeThePeriod()
    {
        // Act
        var month = CreateTool().GetStatusLabel(Args(new { dataInicio = "2026-10-01", dataFim = "2026-10-31" }));
        var invalid = CreateTool().GetStatusLabel(Args(new { dataInicio = "ontem" }));

        // Assert
        Assert.Equal("Consultando suas transações de outubro de 2026...", month);
        Assert.Equal("Consultando suas transações...", invalid);
    }
}
