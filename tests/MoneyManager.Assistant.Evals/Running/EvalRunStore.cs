using System.Text.Json;
using MoneyManager.Assistant.Evals.Cases;
using MoneyManager.Assistant.Evals.Scoring;

namespace MoneyManager.Assistant.Evals.Running;

/// <summary>Identificação da rodada, gravada em <c>run.json</c> e conferida na retomada.</summary>
public sealed record EvalRunInfo(
    string RunId,
    string Model,
    int PromptVersion,
    string PromptSha,
    string CasesSha,
    int CaseCount,
    bool Simulated,
    DateTime StartedAt);

/// <summary>Resultado de um caso, uma linha de <c>results.jsonl</c>.</summary>
public sealed record EvalCaseResult(
    string CaseId,
    string Group,
    string Question,
    string Status,
    string? ErrorCode,
    string Answer,
    IReadOnlyList<EvalToolCall> ToolCalls,
    int Iterations,
    decimal? CostUsd,
    long LatencyMs,
    long InputTokens,
    long OutputTokens,
    long CacheReadInputTokens,
    long CacheCreationInputTokens,
    bool ToolCorrect,
    bool? ArgumentsCorrect,
    bool? ValueCorrect,
    bool Passed,
    IReadOnlyList<string> Failures,
    DateTime FinishedAt,
    int ProposedTransactions = 0);

/// <summary>
/// Pasta da rodada: <c>run.json</c>, <c>results.jsonl</c> (um caso por linha, gravado assim que o
/// caso termina) e <c>report.md</c>. Uma rodada interrompida continua de onde parou: os casos já
/// gravados não são repetidos.
/// </summary>
public sealed class EvalRunStore
{
    private const string InfoFile = "run.json";
    private const string ResultsFile = "results.jsonl";
    public const string ReportFile = "report.md";

    private static readonly JsonSerializerOptions LineOptions = new(EvalCaseLoader.JsonOptions) { WriteIndented = false };
    private static readonly JsonSerializerOptions FileOptions = new(EvalCaseLoader.JsonOptions) { WriteIndented = true };

    private EvalRunStore(string directory, EvalRunInfo info)
    {
        Directory = directory;
        Info = info;
    }

    public string Directory { get; }

    public EvalRunInfo Info { get; }

    public string ReportPath => Path.Combine(Directory, ReportFile);

    public static EvalRunStore Create(string outputRoot, EvalRunInfo info)
    {
        var directory = Path.Combine(outputRoot, info.RunId);
        if (System.IO.Directory.Exists(directory))
            throw new InvalidOperationException($"A rodada {info.RunId} já existe. Use --resume {info.RunId} para continuar.");

        System.IO.Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, InfoFile), JsonSerializer.Serialize(info, FileOptions));
        return new EvalRunStore(directory, info);
    }

    public static EvalRunStore Open(string outputRoot, string runId)
    {
        var directory = Path.Combine(outputRoot, runId);
        var infoPath = Path.Combine(directory, InfoFile);
        if (!File.Exists(infoPath))
            throw new InvalidOperationException($"Rodada {runId} não encontrada em {outputRoot}.");

        var info = JsonSerializer.Deserialize<EvalRunInfo>(File.ReadAllText(infoPath), FileOptions)
                   ?? throw new InvalidOperationException($"run.json inválido em {directory}.");
        return new EvalRunStore(directory, info);
    }

    /// <summary>Resultados já gravados; uma última linha incompleta (interrupção na escrita) é ignorada.</summary>
    public List<EvalCaseResult> LoadResults()
    {
        var path = Path.Combine(Directory, ResultsFile);
        if (!File.Exists(path))
            return [];

        var results = new List<EvalCaseResult>();
        foreach (var line in File.ReadLines(path).Where(line => !string.IsNullOrWhiteSpace(line)))
        {
            try
            {
                if (JsonSerializer.Deserialize<EvalCaseResult>(line, LineOptions) is { } result)
                    results.Add(result);
            }
            catch (JsonException)
            {
                // Linha cortada no meio: o caso é refeito
            }
        }

        // Caso repetido (retomada depois de uma linha cortada): vale o último
        return results.GroupBy(result => result.CaseId).Select(group => group.Last()).ToList();
    }

    public void Append(EvalCaseResult result)
    {
        var path = Path.Combine(Directory, ResultsFile);
        var endsMidLine = File.Exists(path) && new FileInfo(path).Length > 0 && LastByte(path) != (byte)'\n';

        using var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read);
        using var writer = new StreamWriter(stream);
        // Linha cortada por uma interrupção: a nova começa na linha seguinte
        if (endsMidLine)
            writer.WriteLine();
        writer.WriteLine(JsonSerializer.Serialize(result, LineOptions));
        writer.Flush();
        stream.Flush(flushToDisk: true);
    }

    public void WriteReport(string markdown) => File.WriteAllText(ReportPath, markdown);

    private static int LastByte(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        stream.Seek(-1, SeekOrigin.End);
        return stream.ReadByte();
    }
}
