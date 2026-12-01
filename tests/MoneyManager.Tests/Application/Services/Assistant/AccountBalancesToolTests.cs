using MoneyManager.Application.Services.Assistant;
using MoneyManager.Application.Services.Assistant.Tools;
using MoneyManager.Domain.Enums;
using Xunit;
using static MoneyManager.Tests.Application.Services.Assistant.AssistantToolScenario;

namespace MoneyManager.Tests.Application.Services.Assistant;

public class AccountBalancesToolTests
{
    private readonly AssistantToolScenario _scenario = new();

    private Task<AssistantToolResult> RunAsync(string json = "{}")
        => new AccountBalancesTool(_scenario.CreateUnitOfWork()).ExecuteAsync(new ToolContext(UserId), Args(json), CancellationToken.None);

    [Fact]
    public async Task ExecuteAsync_ShouldReturnActiveAccountsAndTotalPerCurrency()
    {
        // Arrange
        _scenario.AddAccount(UserId, "acc-1", "Nubank", 1500.25m).Type = AccountType.Checking;
        _scenario.AddAccount(UserId, "acc-2", "Poupança Caixa", 3000m).Type = AccountType.Savings;
        _scenario.AddAccount(UserId, "acc-3", "Wise", 200m, "USD");
        _scenario.AddAccount(UserId, "acc-4", "Conta encerrada", 999m).IsDeleted = true;

        // Act
        var result = await RunAsync();

        // Assert
        Assert.False(result.IsError);
        var content = ParseContent(result);
        Assert.Equal(3, content.GetProperty("quantidadeContas").GetInt32());
        var accounts = content.GetProperty("contas").EnumerateArray().ToList();
        Assert.Equal(new[] { "Poupança Caixa", "Nubank", "Wise" }, accounts.Select(account => account.GetProperty("nome").GetString()));
        Assert.Equal("poupança", accounts[0].GetProperty("tipo").GetString());

        var totals = content.GetProperty("totalPorMoeda").EnumerateArray()
            .ToDictionary(total => total.GetProperty("moeda").GetString()!, total => total.GetProperty("total").GetDecimal());
        Assert.Equal(4500.25m, totals["BRL"]);
        Assert.Equal(200m, totals["USD"]);
        Assert.DoesNotContain("Conta encerrada", result.ModelContent);

        Assert.Equal(3, result.Display!.Rows.Count);
        Assert.Equal("4500.25", result.Summary.Split("BRL ")[1].Split(';')[0]);
        Assert.Null(result.Source);
    }

    [Fact]
    public async Task ExecuteAsync_WithoutAccounts_ShouldReturnEmptyListWithoutError()
    {
        // Act
        var result = await RunAsync();

        // Assert
        Assert.False(result.IsError);
        Assert.Equal(0, ParseContent(result).GetProperty("quantidadeContas").GetInt32());
        Assert.Empty(result.Display!.Rows);
    }

    [Fact]
    public async Task ExecuteAsync_ShouldNeverReturnAnotherUsersAccounts()
    {
        // Arrange
        _scenario.AddAccount(UserId, "acc-1", "Minha conta", 10m);
        _scenario.AddAccount(OtherUserId, "acc-2", "Conta do outro", 1_000_000m);

        // Act: um userId nos argumentos é ignorado; vale o do contexto
        var result = await RunAsync($$"""{"userId":"{{OtherUserId}}"}""");

        // Assert
        Assert.Contains("Minha conta", result.ModelContent);
        Assert.DoesNotContain("Conta do outro", result.ModelContent);
    }

    [Fact]
    public async Task ExecuteAsync_WithNonObjectArguments_ShouldReturnError()
    {
        // Act
        var result = await RunAsync("[1,2]");

        // Assert
        Assert.True(result.IsError);
        Assert.Equal(AssistantToolErrorCodes.InvalidArguments, result.ErrorCode);
    }
}
