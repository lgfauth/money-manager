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

public class CardInvoiceToolTests
{
    private static readonly ToolContext Context = new(UserId);

    private readonly AssistantToolScenario _scenario = new();

    public CardInvoiceToolTests()
    {
        _scenario.AddCard(UserId, "card-nu", "Nubank Roxinho").ClosingDay = 5;
        _scenario.AddCard(UserId, "card-itau", "Itaú Visa").ClosingDay = 20;

        AddInvoice(UserId, "card-nu", "2026-11", InvoiceStatus.Paid, 950m, paidAmount: 950m, paidAt: new DateTime(2026, 11, 12));
        AddInvoice(UserId, "card-nu", "2026-12", InvoiceStatus.Open, 1234.56m);
        AddInvoice(UserId, "card-nu", "2027-01", InvoiceStatus.Pending, 300m);
        AddInvoice(UserId, "card-itau", "2026-10", InvoiceStatus.Overdue, 410m);
        AddInvoice(UserId, "card-itau", "2026-12", InvoiceStatus.Open, 500m);
    }

    private CreditCardInvoice AddInvoice(
        string userId,
        string cardId,
        string reference,
        InvoiceStatus status,
        decimal total,
        decimal? paidAmount = null,
        DateTime? paidAt = null)
    {
        var (year, month) = (int.Parse(reference[..4]), int.Parse(reference[5..]));
        var invoice = new CreditCardInvoice
        {
            UserId = userId,
            CreditCardId = cardId,
            ReferenceMonth = reference,
            ClosingDate = new DateTime(year, month, 5),
            DueDate = new DateTime(year, month, 12),
            Status = status,
            TotalAmount = total,
            PaidAmount = paidAmount,
            PaidAt = paidAt
        };
        _scenario.Invoices.Add(invoice);
        return invoice;
    }

    private Task<AssistantToolResult> RunAsync(object arguments, MoneyManager.Domain.Interfaces.IUnitOfWork? unitOfWork = null)
        => new CardInvoiceTool(unitOfWork ?? _scenario.CreateUnitOfWork(), Time, new CardInvoiceToolValidator())
            .ExecuteAsync(Context, Args(arguments), CancellationToken.None);

    private static List<JsonElement> Invoices(AssistantToolResult result)
        => ParseContent(result).GetProperty("faturas").EnumerateArray().ToList();

    [Fact]
    public async Task ExecuteAsync_WithoutArguments_ShouldReturnOpenInvoiceOfEachCardWithTotal()
    {
        // Act
        var result = await RunAsync(new { });

        // Assert
        Assert.False(result.IsError);
        var invoices = Invoices(result);
        Assert.Equal(2, invoices.Count);
        var itau = invoices[0];
        Assert.Equal("Itaú Visa", itau.GetProperty("cartao").GetString());
        Assert.Equal("2026-12", itau.GetProperty("mesReferencia").GetString());
        Assert.Equal(500m, itau.GetProperty("valor").GetDecimal());
        Assert.Equal("2026-12-12", itau.GetProperty("vencimento").GetString());
        Assert.Equal("2026-12-05", itau.GetProperty("fechamento").GetString());
        Assert.Equal("aberta", itau.GetProperty("situacao").GetString());
        Assert.Equal(1234.56m, invoices[1].GetProperty("valor").GetDecimal());

        var total = Assert.Single(ParseContent(result).GetProperty("totalPorMoeda").EnumerateArray());
        Assert.Equal(1734.56m, total.GetProperty("total").GetDecimal());

        Assert.Equal(2, result.Display!.Rows.Count);
        Assert.Equal("12/2026", result.Display.Rows[0]["reference"]);
        Assert.Null(result.Source);
    }

    [Theory]
    [InlineData("nubank")]
    [InlineData("ROXINHO")]
    [InlineData("Nubank Roxinho")]
    public async Task ExecuteAsync_WithCardName_ShouldReturnThatCardOnly(string card)
    {
        // Act
        var invoice = Assert.Single(Invoices(await RunAsync(new { cartao = card })));

        // Assert
        Assert.Equal("Nubank Roxinho", invoice.GetProperty("cartao").GetString());
        Assert.Equal(1234.56m, invoice.GetProperty("valor").GetDecimal());
    }

    [Fact]
    public async Task ExecuteAsync_WithAccentInsensitiveName_ShouldFindCard()
    {
        // Act
        var invoice = Assert.Single(Invoices(await RunAsync(new { cartao = "itau" })));

        // Assert
        Assert.Equal("Itaú Visa", invoice.GetProperty("cartao").GetString());
    }

    [Fact]
    public async Task ExecuteAsync_WithReferenceMonth_ShouldReturnThatMonthsInvoice()
    {
        // Act
        var result = await RunAsync(new { cartao = "nubank", mesReferencia = "2026-11" });

        // Assert
        var invoice = Assert.Single(Invoices(result));
        Assert.Equal(950m, invoice.GetProperty("valor").GetDecimal());
        Assert.Equal("paga", invoice.GetProperty("situacao").GetString());
        Assert.Equal(950m, invoice.GetProperty("valorPago").GetDecimal());
        Assert.Equal("2026-11-12", invoice.GetProperty("pagaEm").GetString());
        Assert.Equal("Faturas de 11/2026", result.Display!.Title);
    }

    [Fact]
    public async Task ExecuteAsync_WithMonthWithoutInvoice_ShouldSayNotFoundPerCard()
    {
        // Act
        var result = await RunAsync(new { mesReferencia = "2026-10" });

        // Assert
        var invoices = Invoices(result);
        Assert.True(invoices.Single(i => i.GetProperty("cartao").GetString() == "Itaú Visa").GetProperty("encontrada").GetBoolean());
        var nubank = invoices.Single(i => i.GetProperty("cartao").GetString() == "Nubank Roxinho");
        Assert.False(nubank.GetProperty("encontrada").GetBoolean());
        Assert.Contains("2026-10", nubank.GetProperty("mensagem").GetString());
        Assert.Single(result.Display!.Rows);
    }

    [Fact]
    public async Task ExecuteAsync_WhenNoInvoiceIsMarkedOpen_ShouldUseInvoiceThatReceivesTodaysPurchases()
    {
        // Arrange: a fatura de 12/2026 do Nubank ainda está como futura (status não atualizado)
        _scenario.Invoices.Single(i => i.CreditCardId == "card-nu" && i.ReferenceMonth == "2026-12").Status = InvoiceStatus.Pending;

        // Act: hoje é 01/12, antes do fechamento no dia 5
        var invoice = Assert.Single(Invoices(await RunAsync(new { cartao = "nubank" })));

        // Assert
        Assert.Equal("2026-12", invoice.GetProperty("mesReferencia").GetString());
        Assert.Equal("futura", invoice.GetProperty("situacao").GetString());
    }

    [Fact]
    public async Task ExecuteAsync_WithAmbiguousName_ShouldReturnErrorListingMatches()
    {
        // Arrange
        _scenario.AddCard(UserId, "card-nu2", "Nubank Ultravioleta");

        // Act
        var result = await RunAsync(new { cartao = "nubank" });

        // Assert
        Assert.True(result.IsError);
        Assert.Equal(AssistantToolErrorCodes.NotFound, result.ErrorCode);
        Assert.Contains("ambíguo", result.ModelContent);
        Assert.Contains("Nubank Ultravioleta", result.ModelContent);
    }

    [Fact]
    public async Task ExecuteAsync_WithUnknownCard_ShouldReturnErrorListingUserCards()
    {
        // Act
        var result = await RunAsync(new { cartao = "Inter" });

        // Assert
        Assert.True(result.IsError);
        Assert.Equal(AssistantToolErrorCodes.NotFound, result.ErrorCode);
        Assert.Contains("Itaú Visa", result.ModelContent);
        Assert.Contains("Nubank Roxinho", result.ModelContent);
    }

    [Theory]
    [InlineData("""{"mesReferencia":"2026-13"}""")]
    [InlineData("""{"mesReferencia":"10/2026"}""")]
    [InlineData("""{"mesReferencia":"2026-1"}""")]
    public async Task ExecuteAsync_WithInvalidReferenceMonth_ShouldReturnErrorToModel(string json)
    {
        // Act
        var result = await new CardInvoiceTool(_scenario.CreateUnitOfWork(), Time, new CardInvoiceToolValidator())
            .ExecuteAsync(Context, Args(json), CancellationToken.None);

        // Assert
        Assert.True(result.IsError);
        Assert.Equal(AssistantToolErrorCodes.InvalidArguments, result.ErrorCode);
        Assert.Contains("AAAA-MM", result.ModelContent);
    }

    [Fact]
    public async Task ExecuteAsync_WithoutCards_ShouldSaySoWithoutError()
    {
        // Arrange
        _scenario.Cards.Clear();

        // Act
        var result = await RunAsync(new { });

        // Assert
        Assert.False(result.IsError);
        Assert.Equal(0, ParseContent(result).GetProperty("quantidadeCartoes").GetInt32());
        Assert.Null(result.Display);
    }

    [Fact]
    public async Task ExecuteAsync_ShouldIgnoreOtherUsersCardsAndInvoicesAndNeverWrite()
    {
        // Arrange: outro usuário com cartão de mesmo nome e fatura aberta
        _scenario.AddCard(OtherUserId, "card-other", "Nubank Roxinho");
        AddInvoice(OtherUserId, "card-other", "2026-12", InvoiceStatus.Open, 99999m);
        // Fatura excluída do próprio usuário não aparece
        AddInvoice(UserId, "card-itau", "2026-11", InvoiceStatus.Paid, 777m).IsDeleted = true;
        var unitOfWork = _scenario.CreateUnitOfWork();

        // Act
        var open = await RunAsync(new { cartao = "nubank" }, unitOfWork);
        var deleted = await RunAsync(new { cartao = "itau", mesReferencia = "2026-11" }, unitOfWork);

        // Assert
        Assert.Equal(1234.56m, Assert.Single(Invoices(open)).GetProperty("valor").GetDecimal());
        Assert.False(Assert.Single(Invoices(deleted)).GetProperty("encontrada").GetBoolean());
        await unitOfWork.CreditCardInvoices.DidNotReceiveWithAnyArgs().AddAsync(default!);
        await unitOfWork.CreditCardInvoices.DidNotReceiveWithAnyArgs().UpdateAsync(default!);
    }

    [Fact]
    public void GetStatusLabel_ShouldNameTheCard()
    {
        // Act
        var tool = new CardInvoiceTool(_scenario.CreateUnitOfWork(), Time, new CardInvoiceToolValidator());

        // Assert
        Assert.Equal("Consultando a fatura do cartão Nubank...", tool.GetStatusLabel(Args(new { cartao = "Nubank" })));
        Assert.Equal("Consultando as faturas dos seus cartões...", tool.GetStatusLabel(Args(new { })));
    }
}
