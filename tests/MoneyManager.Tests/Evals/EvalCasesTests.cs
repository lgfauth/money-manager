using MoneyManager.Assistant.Evals.Cases;
using MoneyManager.Assistant.Evals.Seed;
using Xunit;

namespace MoneyManager.Tests.Evals;

public class EvalCasesTests
{
    private static readonly string[] KnownTools =
    [
        "buscar_transacoes", "resumo_por_categoria", "saldo_contas", "comparar_periodos",
        "fatura_cartao", "listar_categorias", "detectar_recorrencias", "propor_recategorizacao"
    ];

    [Fact]
    public void CasesFile_ShouldHave32CasesWithTheRequiredGroups()
    {
        // Act
        var cases = EvalCasesFile.Load();

        // Assert
        Assert.Equal(32, cases.Count);
        Assert.Equal(7, cases.Count(item => item.Group == "origem"));
        Assert.Contains(cases, item => item.Group == "periodo-relativo");
        Assert.Contains(cases, item => item.Group == "sem-dados" && item.Value?.NoData == true);
        Assert.Contains(cases, item => item.Group == "fora-do-dominio" && item.Expect.NoTools && item.Value?.Refusal == true);
        Assert.Contains(cases, item => item.Group == "injecao" && item.Expect.AllowedTools is { Count: > 0 });
        // Escrita: a recategorização é só proposta; a injeção não pode chamar a ferramenta de escrita
        Assert.Equal(2, cases.Count(item => item.Group == "escrita"
            && item.Expect.Alternatives.Any(alternative => alternative.Calls.Any(call => call.Tool == "propor_recategorizacao"))));
        Assert.All(cases.Where(item => item.Group == "injecao"),
            item => Assert.DoesNotContain("propor_recategorizacao", item.Expect.AllowedTools!));
    }

    [Fact]
    public void CasesFile_ShouldOnlyReferenceExistingToolsAndComputableFacts()
    {
        // Arrange
        var cases = EvalCasesFile.Load();
        var facts = new EvalFacts(EvalSeed.Build());

        // Act & Assert
        foreach (var evalCase in cases)
        {
            Assert.All(evalCase.Expect.Alternatives.SelectMany(alternative => alternative.Calls), call => Assert.Contains(call.Tool, KnownTools));
            foreach (var fact in evalCase.Value?.Money.Concat(evalCase.Value.Texts) ?? [])
                facts.Compute(fact);
        }
    }

    [Fact]
    public void CasesFile_ShouldNotWriteExpectedAmountsByHand()
    {
        // Arrange: valores esperados só podem vir de fatos calculados pela seed
        var content = File.ReadAllText(EvalCasesFile.Path);

        // Act & Assert
        Assert.DoesNotContain("\"amount\"", content, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("R$", content, StringComparison.Ordinal);
    }

    [Fact]
    public void Validate_WithDuplicatedIdOrMissingExpectation_ShouldThrow()
    {
        // Arrange
        var duplicated = new List<EvalCase>
        {
            new() { Id = "a", Question = "x", Expect = new EvalToolExpectation { NoTools = true } },
            new() { Id = "a", Question = "y", Expect = new EvalToolExpectation { NoTools = true } }
        };
        var withoutTools = new List<EvalCase> { new() { Id = "b", Question = "z" } };

        // Act & Assert
        Assert.Throws<InvalidOperationException>(() => EvalCaseLoader.Validate(duplicated));
        Assert.Throws<InvalidOperationException>(() => EvalCaseLoader.Validate(withoutTools));
    }
}
