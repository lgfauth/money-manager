using System.Globalization;
using System.Text;
using MoneyManager.Assistant.Evals.Cases;
using MoneyManager.Assistant.Evals.Running;
using MoneyManager.Assistant.Evals.Seed;

namespace MoneyManager.Assistant.Evals.Reporting;

/// <summary>Métricas de uma rodada, calculadas a partir dos resultados gravados.</summary>
public sealed record EvalSummary(
    int CaseCount,
    int Completed,
    int ToolCorrect,
    int ArgumentsCorrect,
    int ArgumentsApplicable,
    int ValueCorrect,
    int ValueApplicable,
    int Passed,
    int Failed,
    double AverageIterations,
    decimal TotalCostUsd,
    long InputTokens,
    long OutputTokens,
    long CacheReadInputTokens,
    long CacheCreationInputTokens)
{
    public double ToolAccuracy => Completed == 0 ? 0 : (double)ToolCorrect / Completed;

    public decimal AverageCostUsd => Completed == 0 ? 0 : TotalCostUsd / Completed;

    public static EvalSummary From(IReadOnlyList<EvalCaseResult> results, int caseCount) => new(
        caseCount,
        results.Count,
        results.Count(result => result.ToolCorrect),
        results.Count(result => result.ArgumentsCorrect == true),
        results.Count(result => result.ArgumentsCorrect is not null),
        results.Count(result => result.ValueCorrect == true),
        results.Count(result => result.ValueCorrect is not null),
        results.Count(result => result.Passed),
        results.Count(result => result.Status is not ("Ok" or "Refused")),
        results.Count == 0 ? 0 : results.Average(result => result.Iterations),
        results.Sum(result => result.CostUsd ?? 0m),
        results.Sum(result => result.InputTokens),
        results.Sum(result => result.OutputTokens),
        results.Sum(result => result.CacheReadInputTokens),
        results.Sum(result => result.CacheCreationInputTokens));
}

/// <summary>Relatório em Markdown de uma rodada: resumo, grupos, tabela de casos e detalhe das falhas.</summary>
public static class EvalReport
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");
    private const int MaxAnswerLength = 700;

    public static string Build(EvalRunInfo info, IReadOnlyList<EvalCase> cases, IReadOnlyList<EvalCaseResult> results, double minToolAccuracy)
    {
        var order = cases.Select((item, index) => (item.Id, index)).ToDictionary(pair => pair.Id, pair => pair.index);
        var ordered = results.OrderBy(result => order.GetValueOrDefault(result.CaseId, int.MaxValue)).ToList();
        var summary = EvalSummary.From(ordered, cases.Count);
        var builder = new StringBuilder();

        builder.AppendLine($"# Avaliação do assistente — {info.RunId}");
        builder.AppendLine();
        if (info.Simulated)
        {
            builder.AppendLine("> **Rodada simulada.** O modelo foi substituído por um roteiro que chama as ferramentas esperadas e repete o que elas devolvem.");
            builder.AppendLine("> Ela confere a seed, os valores esperados e o executor contra o MongoDB, **não** a qualidade do modelo.");
            builder.AppendLine("> Tokens e custo são **estimados** (cerca de 3,5 caracteres por token, sem cache de prompt).");
            builder.AppendLine();
        }

        builder.AppendLine($"- **Modelo:** `{info.Model}`");
        builder.AppendLine($"- **Prompt:** versão {info.PromptVersion} (`sha256:{info.PromptSha}`)");
        builder.AppendLine($"- **Casos:** {summary.Completed} de {summary.CaseCount} concluídos (`cases.json` `sha256:{info.CasesSha}`)");
        builder.AppendLine($"- **Data de hoje para o assistente:** {EvalSeed.Today:dd/MM/yyyy} (seed fixa, semente {EvalSeed.RandomSeed})");
        builder.AppendLine($"- **Início:** {info.StartedAt:yyyy-MM-dd HH:mm} UTC");
        builder.AppendLine();

        builder.AppendLine("## Resumo");
        builder.AppendLine();
        builder.AppendLine("| Métrica | Resultado |");
        builder.AppendLine("|---|---|");
        builder.AppendLine($"| Acerto de ferramenta | {Ratio(summary.ToolCorrect, summary.Completed)} |");
        builder.AppendLine($"| Acerto de argumentos | {Ratio(summary.ArgumentsCorrect, summary.ArgumentsApplicable)} |");
        builder.AppendLine($"| Acerto de valor (tolerância de R$ 0,01) | {Ratio(summary.ValueCorrect, summary.ValueApplicable)} |");
        builder.AppendLine($"| Casos aprovados em todos os critérios | {Ratio(summary.Passed, summary.Completed)} |");
        builder.AppendLine($"| Respostas com erro ou tempo esgotado | {summary.Failed} |");
        builder.AppendLine($"| Média de iterações | {summary.AverageIterations.ToString("0.00", PtBr)} |");
        builder.AppendLine($"| Custo total{(info.Simulated ? " (estimado)" : string.Empty)} | US$ {summary.TotalCostUsd.ToString("0.0000", PtBr)} |");
        builder.AppendLine($"| Custo médio por caso{(info.Simulated ? " (estimado)" : string.Empty)} | US$ {summary.AverageCostUsd.ToString("0.0000", PtBr)} |");
        builder.AppendLine($"| Tokens: entrada / saída / cache lido / cache gravado | {summary.InputTokens:N0} / {summary.OutputTokens:N0} / {summary.CacheReadInputTokens:N0} / {summary.CacheCreationInputTokens:N0} |");
        var goal = summary.ToolAccuracy >= minToolAccuracy ? "atingida" : "**não atingida**";
        builder.AppendLine($"| Meta de acerto de ferramenta ({(minToolAccuracy * 100).ToString("0", PtBr)}%) | {goal} |");
        builder.AppendLine();

        builder.AppendLine("## Por grupo");
        builder.AppendLine();
        builder.AppendLine("| Grupo | Casos | Ferramenta | Argumentos | Valor |");
        builder.AppendLine("|---|---|---|---|---|");
        foreach (var group in ordered.GroupBy(result => result.Group))
        {
            var items = group.ToList();
            builder.AppendLine($"| {group.Key} | {items.Count} | {Ratio(items.Count(item => item.ToolCorrect), items.Count)} | " +
                               $"{Ratio(items.Count(item => item.ArgumentsCorrect == true), items.Count(item => item.ArgumentsCorrect is not null))} | " +
                               $"{Ratio(items.Count(item => item.ValueCorrect == true), items.Count(item => item.ValueCorrect is not null))} |");
        }
        builder.AppendLine();

        builder.AppendLine("## Casos");
        builder.AppendLine();
        builder.AppendLine("| Caso | Pergunta | Ferramentas chamadas | Ferr. | Arg. | Valor | Iter. | Custo (US$) | Status |");
        builder.AppendLine("|---|---|---|---|---|---|---|---|---|");
        foreach (var result in ordered)
        {
            var tools = result.ToolCalls.Count == 0 ? "—" : string.Join(", ", result.ToolCalls.Select(call => call.Name));
            builder.AppendLine($"| {result.CaseId} | {Escape(result.Question)} | {tools} | {Mark(result.ToolCorrect)} | {Mark(result.ArgumentsCorrect)} | " +
                               $"{Mark(result.ValueCorrect)} | {result.Iterations} | {(result.CostUsd ?? 0m).ToString("0.0000", PtBr)} | {result.Status} |");
        }
        builder.AppendLine();

        var withProposals = ordered.Where(result => result.ProposedTransactions > 0).ToList();
        if (withProposals.Count > 0)
        {
            builder.AppendLine("**Transações em propostas de recategorização:** " +
                               string.Join(", ", withProposals.Select(result => $"{result.CaseId} ({result.ProposedTransactions})")) + ".");
            builder.AppendLine();
        }

        var pending = cases.Where(item => !results.Any(result => result.CaseId == item.Id)).ToList();
        if (pending.Count > 0)
        {
            builder.AppendLine($"**Casos não executados ({pending.Count}):** {string.Join(", ", pending.Select(item => item.Id))}. Use `--resume {info.RunId}` para continuar.");
            builder.AppendLine();
        }

        var failures = ordered.Where(result => !result.Passed).ToList();
        builder.AppendLine("## Falhas");
        builder.AppendLine();
        if (failures.Count == 0)
            builder.AppendLine("Nenhuma.");

        foreach (var result in failures)
        {
            builder.AppendLine($"### {result.CaseId} — {Escape(result.Question)}");
            builder.AppendLine();
            foreach (var failure in result.Failures)
                builder.AppendLine($"- {Escape(failure)}");
            foreach (var call in result.ToolCalls)
                builder.AppendLine($"- Chamada: `{call.Name}` `{call.ArgumentsJson}`{(call.IsSuccess ? string.Empty : " (erro)")}");
            builder.AppendLine();
            var answer = result.Answer.Length > MaxAnswerLength ? result.Answer[..MaxAnswerLength] + "…" : result.Answer;
            builder.AppendLine("> " + answer.Replace("\n", "\n> ", StringComparison.Ordinal));
            builder.AppendLine();
        }

        return builder.ToString();
    }

    private static string Ratio(int hits, int total)
        => total == 0 ? "—" : $"{hits}/{total} ({((double)hits / total * 100).ToString("0.0", PtBr)}%)";

    private static string Mark(bool? value) => value switch
    {
        true => "✅",
        false => "❌",
        null => "—"
    };

    private static string Escape(string text) => text.Replace("|", "\\|", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal);
}
