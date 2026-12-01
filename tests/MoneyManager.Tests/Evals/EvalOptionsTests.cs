using MoneyManager.Assistant.Evals.Running;
using Xunit;

namespace MoneyManager.Tests.Evals;

public class EvalOptionsTests
{
    [Fact]
    public void Parse_ShouldReadModelPromptAndFlags()
    {
        // Act
        var options = EvalOptions.Parse(["--model", "claude-sonnet-5-5", "--prompt-version", "2", "--prompt-file", "p.md", "--simulate", "--min-tool-accuracy", "0.85"]);

        // Assert
        Assert.Equal("claude-sonnet-5-5", options.Model);
        Assert.Equal(2, options.PromptVersion);
        Assert.Equal("p.md", options.PromptFile);
        Assert.True(options.Simulate);
        Assert.Equal(0.85, options.MinToolAccuracy);
        Assert.Equal(EvalDatabase.DefaultName, options.Database);
    }

    [Theory]
    [InlineData("--prompt-version", "2")]
    [InlineData("--prompt-version", "0")]
    [InlineData("--min-tool-accuracy", "1.5")]
    [InlineData("--desconhecida")]
    [InlineData("--model")]
    [InlineData("--resume", "rodada", "--model", "claude-haiku-5-5")]
    public void Parse_WithInvalidCombination_ShouldThrow(params string[] args)
    {
        // Act & Assert
        Assert.Throws<ArgumentException>(() => EvalOptions.Parse(args));
    }
}
