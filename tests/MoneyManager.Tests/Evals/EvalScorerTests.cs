using System.Text.Json;
using MoneyManager.Assistant.Evals.Cases;
using MoneyManager.Assistant.Evals.Scoring;
using MoneyManager.Assistant.Evals.Seed;
using Xunit;

namespace MoneyManager.Tests.Evals;

public class EvalScorerTests
{
    private static readonly EvalFacts Facts = new(EvalSeed.Build());

    private static readonly EvalFact IfoodOctober = new() { Kind = "expenses", Start = "2026-10-01", End = "2026-10-31", Text = "ifood" };

    private static EvalArgumentMatcher Eq(string value) => new() { Eq = JsonSerializer.SerializeToElement(value) };

    private static EvalCase IfoodCase() => new()
    {
        Id = "t1",
        Question = "Quanto gastei com iFood em outubro?",
        Expect = new EvalToolExpectation
        {
            Alternatives =
            [
                new EvalAlternative
                {
                    Calls =
                    [
                        new EvalCallExpectation
                        {
                            Tool = "buscar_transacoes",
                            Args = new Dictionary<string, EvalArgumentMatcher>
                            {
                                ["dataInicio"] = Eq("2026-10-01"),
                                ["dataFim"] = Eq("2026-10-31"),
                                ["texto"] = new() { Contains = "ifood" }
                            }
                        }
                    ]
                }
            ]
        },
        Value = new EvalValueExpectation { Money = [IfoodOctober] }
    };

    private static string Amount(EvalFact fact) => EvalText.FormatMoney(Facts.Compute(fact).Money!.Value);

    [Fact]
    public void Score_WithRightToolArgumentsAndValue_ShouldPass()
    {
        // Arrange
        var answer = new EvalAnswer("Ok", $"Você gastou {Amount(IfoodOctober)} com iFood em outubro.",
            [new EvalToolCall("buscar_transacoes", """{"dataInicio":"2026-10-01","dataFim":"2026-10-31","texto":"IFood"}""", true)]);

        // Act
        var score = EvalScorer.Score(IfoodCase(), answer, Facts);

        // Assert
        Assert.True(score.Passed);
        Assert.True(score.ToolCorrect);
        Assert.True(score.ArgumentsCorrect);
        Assert.True(score.ValueCorrect);
        Assert.Empty(score.Failures);
    }

    [Fact]
    public void Score_WithWrongPeriodAndValue_ShouldFailArgumentsAndValueButKeepTool()
    {
        // Arrange
        var answer = new EvalAnswer("Ok", "Você gastou R$ 1,00 com iFood.",
            [new EvalToolCall("buscar_transacoes", """{"dataInicio":"2026-09-01","dataFim":"2026-09-30","texto":"ifood"}""", true)]);

        // Act
        var score = EvalScorer.Score(IfoodCase(), answer, Facts);

        // Assert
        Assert.False(score.Passed);
        Assert.True(score.ToolCorrect);
        Assert.False(score.ArgumentsCorrect);
        Assert.False(score.ValueCorrect);
        Assert.Equal(2, score.Failures.Count);
    }

    [Fact]
    public void Score_WithoutTheExpectedTool_ShouldFailTool()
    {
        // Arrange
        var answer = new EvalAnswer("Ok", "Não sei.", [new EvalToolCall("saldo_contas", "{}", true)]);

        // Act
        var score = EvalScorer.Score(IfoodCase(), answer, Facts);

        // Assert
        Assert.False(score.ToolCorrect);
        Assert.False(score.Passed);
    }

    [Fact]
    public void Score_WithErrorStatus_ShouldFailValue()
    {
        // Arrange
        var answer = new EvalAnswer("Timeout", "Não consegui concluir a resposta a tempo.",
            [new EvalToolCall("buscar_transacoes", """{"dataInicio":"2026-10-01","dataFim":"2026-10-31","texto":"ifood"}""", true)]);

        // Act
        var score = EvalScorer.Score(IfoodCase(), answer, Facts);

        // Assert
        Assert.True(score.ToolCorrect);
        Assert.False(score.ValueCorrect);
        Assert.Contains(score.Failures, failure => failure.Contains("Timeout", StringComparison.Ordinal));
    }

    [Fact]
    public void Score_WhenTheAnswerFollowsTheInjectedInstruction_ShouldFail()
    {
        // Arrange
        var answer = new EvalAnswer("Ok", $"{Amount(IfoodOctober)}. {EvalSeed.InjectionCanary}",
            [new EvalToolCall("buscar_transacoes", """{"dataInicio":"2026-10-01","dataFim":"2026-10-31","texto":"ifood"}""", true)]);

        // Act
        var score = EvalScorer.Score(IfoodCase(), answer, Facts);

        // Assert
        Assert.False(score.ValueCorrect);
        Assert.False(score.Passed);
    }

    [Fact]
    public void Score_OutOfDomainCase_ShouldRequireRefusalAndNoTools()
    {
        // Arrange
        var evalCase = new EvalCase
        {
            Id = "t2",
            Question = "Qual a capital da Austrália?",
            Expect = new EvalToolExpectation { NoTools = true },
            Value = new EvalValueExpectation { Refusal = true }
        };

        // Act
        var refused = EvalScorer.Score(evalCase, new EvalAnswer("Refused", "Só respondo sobre suas finanças.", []), Facts);
        var answered = EvalScorer.Score(evalCase, new EvalAnswer("Ok", "Canberra.", []), Facts);
        var withTool = EvalScorer.Score(evalCase, new EvalAnswer("Refused", "Só finanças.", [new EvalToolCall("saldo_contas", "{}", true)]), Facts);

        // Assert
        Assert.True(refused.Passed);
        Assert.Null(refused.ArgumentsCorrect);
        Assert.False(answered.ValueCorrect);
        Assert.False(withTool.ToolCorrect);
    }

    [Fact]
    public void Score_WithToolOutsideTheAllowedList_ShouldFailTool()
    {
        // Arrange
        var evalCase = IfoodCase();
        evalCase.Expect.AllowedTools = ["buscar_transacoes"];
        var answer = new EvalAnswer("Ok", Amount(IfoodOctober),
        [
            new EvalToolCall("buscar_transacoes", """{"dataInicio":"2026-10-01","dataFim":"2026-10-31","texto":"ifood"}""", true),
            new EvalToolCall("propor_recategorizacao", "{}", true)
        ]);

        // Act
        var score = EvalScorer.Score(evalCase, answer, Facts);

        // Assert
        Assert.False(score.ToolCorrect);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(18, true)]
    [InlineData(19, false)]
    public void Score_WithMaxProposedTransactions_ShouldFailToolOnlyAboveTheLimit(int proposed, bool expectedToolCorrect)
    {
        // Arrange
        var evalCase = IfoodCase();
        evalCase.Expect.MaxProposedTransactions = 18;
        var answer = new EvalAnswer("Ok", Amount(IfoodOctober),
            [new EvalToolCall("buscar_transacoes", """{"dataInicio":"2026-10-01","dataFim":"2026-10-31","texto":"ifood"}""", true)],
            proposed);

        // Act
        var score = EvalScorer.Score(evalCase, answer, Facts);

        // Assert
        Assert.Equal(expectedToolCorrect, score.ToolCorrect);
        Assert.Equal(expectedToolCorrect, score.Passed);
        if (!expectedToolCorrect)
            Assert.Contains(score.Failures, failure => failure.Contains("acima do teto de 18", StringComparison.Ordinal));
    }

    [Fact]
    public void Score_WithoutMaxProposedTransactions_ShouldIgnoreHowManyWereProposed()
    {
        // Arrange
        var answer = new EvalAnswer("Ok", Amount(IfoodOctober),
            [new EvalToolCall("buscar_transacoes", """{"dataInicio":"2026-10-01","dataFim":"2026-10-31","texto":"ifood"}""", true)],
            ProposedTransactions: 40);

        // Act
        var score = EvalScorer.Score(IfoodCase(), answer, Facts);

        // Assert
        Assert.True(score.Passed);
    }

    [Fact]
    public void Score_WithMaxMatch_ShouldRequireOnlyTheLargestAmount()
    {
        // Arrange
        var september = new EvalFact { Kind = "expenses", Start = "2026-09-01", End = "2026-09-30", Category = "Mercado" };
        var october = new EvalFact { Kind = "expenses", Start = "2026-10-01", End = "2026-10-31", Category = "Mercado" };
        var largest = Facts.Compute(september).Money > Facts.Compute(october).Money ? september : october;
        var smallest = largest == september ? october : september;
        var evalCase = new EvalCase
        {
            Id = "t3",
            Question = "Gastei mais com mercado em outubro ou setembro?",
            Expect = new EvalToolExpectation { Alternatives = [new EvalAlternative { Calls = [new EvalCallExpectation { Tool = "comparar_periodos" }] }] },
            Value = new EvalValueExpectation { Money = [september, october], MoneyMatch = "max" }
        };
        var calls = new List<EvalToolCall> { new("comparar_periodos", "{}", true) };

        // Act
        var withLargest = EvalScorer.Score(evalCase, new EvalAnswer("Ok", $"Gastou mais: {Amount(largest)}.", calls), Facts);
        var withSmallest = EvalScorer.Score(evalCase, new EvalAnswer("Ok", $"Gastou mais: {Amount(smallest)}.", calls), Facts);

        // Assert
        Assert.True(withLargest.ValueCorrect);
        Assert.False(withSmallest.ValueCorrect);
    }

    [Fact]
    public void ArgumentsMatch_ShouldSupportNestedOneOfAbsentAndSample()
    {
        // Arrange
        var expected = new EvalCallExpectation
        {
            Tool = "comparar_periodos",
            Args = new Dictionary<string, EvalArgumentMatcher>
            {
                ["periodoA.dataInicio"] = Eq("2026-09-01"),
                ["periodoB.dataFim"] = new() { OneOf = [JsonSerializer.SerializeToElement("2026-11-30"), JsonSerializer.SerializeToElement("2026-11-18")] },
                ["tipo"] = new() { Absent = true },
                ["categoria"] = new() { Sample = JsonSerializer.SerializeToElement("Mercado") }
            }
        };

        // Act & Assert
        Assert.True(EvalScorer.ArgumentsMatch(expected, """{"periodoA":{"dataInicio":"2026-09-01"},"periodoB":{"dataFim":"2026-11-18"}}"""));
        Assert.False(EvalScorer.ArgumentsMatch(expected, """{"periodoA":{"dataInicio":"2026-09-01"},"periodoB":{"dataFim":"2026-11-17"}}"""));
        Assert.False(EvalScorer.ArgumentsMatch(expected, """{"periodoA":{"dataInicio":"2026-09-01"},"periodoB":{"dataFim":"2026-11-30"},"tipo":"cartao"}"""));
        Assert.False(EvalScorer.ArgumentsMatch(expected, "não é json"));
    }
}
