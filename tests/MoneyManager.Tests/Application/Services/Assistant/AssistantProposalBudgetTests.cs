using MoneyManager.Application.Services.Assistant;
using Xunit;

namespace MoneyManager.Tests.Application.Services.Assistant;

public class AssistantProposalBudgetTests
{
    [Fact]
    public void TryReserve_WithinLimit_ShouldGrantEverythingRequested()
    {
        // Arrange
        var budget = new AssistantProposalBudget(5);

        // Act
        var first = budget.TryReserve(2);
        var second = budget.TryReserve(3);

        // Assert
        Assert.Equal(2, first);
        Assert.Equal(3, second);
        Assert.Equal(5, budget.Used);
        Assert.Equal(0, budget.Remaining);
    }

    [Fact]
    public void TryReserve_AboveLimit_ShouldGrantOnlyWhatFitsAndThenNothing()
    {
        // Arrange
        var budget = new AssistantProposalBudget(5);
        budget.TryReserve(3);

        // Act
        var partial = budget.TryReserve(4);
        var exhausted = budget.TryReserve(1);

        // Assert
        Assert.Equal(2, partial);
        Assert.Equal(0, exhausted);
        Assert.Equal(5, budget.Used);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    public void TryReserve_WithZeroOrNegativeRequest_ShouldGrantNothing(int requested)
    {
        // Arrange
        var budget = new AssistantProposalBudget(5);

        // Act
        var granted = budget.TryReserve(requested);

        // Assert
        Assert.Equal(0, granted);
        Assert.Equal(0, budget.Used);
    }

    [Fact]
    public async Task TryReserve_FromParallelCalls_ShouldNeverPassTheLimit()
    {
        // Arrange: ferramentas da mesma volta rodam em paralelo
        var budget = new AssistantProposalBudget(25);
        using var start = new ManualResetEventSlim(false);

        // Act
        var calls = Enumerable.Range(0, 200)
            .Select(_ => Task.Run(() =>
            {
                start.Wait();
                return budget.TryReserve(1);
            }))
            .ToArray();
        start.Set();
        var granted = await Task.WhenAll(calls);

        // Assert
        Assert.Equal(25, granted.Sum());
        Assert.Equal(25, budget.Used);
    }

    [Fact]
    public void Release_ShouldReturnReservedSlots()
    {
        // Arrange
        var budget = new AssistantProposalBudget(2);
        budget.TryReserve(2);

        // Act
        budget.Release(1);

        // Assert
        Assert.Equal(1, budget.Remaining);
        Assert.Equal(1, budget.TryReserve(5));
    }

    [Fact]
    public void Release_MoreThanReserved_ShouldNotGoBelowZero()
    {
        // Arrange
        var budget = new AssistantProposalBudget(2);
        budget.TryReserve(1);

        // Act
        budget.Release(10);

        // Assert
        Assert.Equal(0, budget.Used);
        Assert.Equal(2, budget.Remaining);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Constructor_WithInvalidLimit_ShouldUseDefault(int limit)
    {
        // Act
        var budget = new AssistantProposalBudget(limit);

        // Assert
        Assert.Equal(AssistantProposalBudget.DefaultLimit, budget.Limit);
        Assert.Equal(18, AssistantProposalBudget.DefaultLimit);
    }

    [Fact]
    public void LimitReachedMessage_ShouldTellTheLimitAndAskToWarnTheUser()
    {
        // Arrange
        var budget = new AssistantProposalBudget(25);

        // Act
        var message = budget.LimitReachedMessage();

        // Assert
        Assert.Contains("25", message);
        Assert.Contains("avise o usuário", message);
    }
}
