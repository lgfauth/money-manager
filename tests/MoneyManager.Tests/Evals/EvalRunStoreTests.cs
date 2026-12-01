using MoneyManager.Assistant.Evals.Running;
using MoneyManager.Assistant.Evals.Scoring;
using Xunit;

namespace MoneyManager.Tests.Evals;

public class EvalRunStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "mm-evals-tests-" + Guid.NewGuid().ToString("N"));

    private static EvalRunInfo Info(string runId = "rodada") =>
        new(runId, "claude-haiku-5-5", 1, "abc123", "def456", 30, Simulated: false, new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc));

    private static EvalCaseResult Result(string caseId, bool passed = true) => new(
        caseId, "origem", "Pergunta?", "Ok", null, "Resposta", [new EvalToolCall("saldo_contas", "{}", true)],
        2, 0.0012m, 1500, 1000, 200, 800, 0, true, null, passed, passed, [], DateTime.UtcNow);

    [Fact]
    public void Append_ThenOpen_ShouldKeepResultsAndRunInfo()
    {
        // Arrange
        var store = EvalRunStore.Create(_root, Info());

        // Act
        store.Append(Result("q01"));
        store.Append(Result("q02", passed: false));
        var reopened = EvalRunStore.Open(_root, "rodada");
        var results = reopened.LoadResults();

        // Assert
        Assert.Equal(Info(), reopened.Info);
        Assert.Equal(["q01", "q02"], results.Select(result => result.CaseId));
        Assert.False(results[1].Passed);
        Assert.Equal(0.0012m, results[0].CostUsd);
    }

    [Fact]
    public void LoadResults_WithLineCutByInterruption_ShouldIgnoreItAndKeepAppending()
    {
        // Arrange
        var store = EvalRunStore.Create(_root, Info());
        store.Append(Result("q01"));
        File.AppendAllText(Path.Combine(store.Directory, "results.jsonl"), """{"caseId":"q02","grou""");

        // Act
        store.Append(Result("q02"));
        var results = store.LoadResults();

        // Assert
        Assert.Equal(["q01", "q02"], results.Select(result => result.CaseId));
    }

    [Fact]
    public void Create_WhenTheRunAlreadyExists_ShouldThrow()
    {
        // Arrange
        EvalRunStore.Create(_root, Info());

        // Act & Assert
        Assert.Throws<InvalidOperationException>(() => EvalRunStore.Create(_root, Info()));
        Assert.Throws<InvalidOperationException>(() => EvalRunStore.Open(_root, "outra"));
    }

    [Theory]
    [InlineData("MoneyManagerEvals", true)]
    [InlineData("mm_eval_ci", true)]
    [InlineData("MoneyManagerDev", false)]
    [InlineData("MoneyAgent", false)]
    public void EnsureSafeName_ShouldOnlyAcceptEvalDatabases(string name, bool accepted)
    {
        // Act
        var exception = Record.Exception(() => EvalDatabase.EnsureSafeName(name));

        // Assert
        Assert.Equal(accepted, exception is null);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }
}
