using System.Text.Json.Serialization;
using FluentValidation;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Interfaces;

namespace MoneyManager.Application.Services.Assistant.Tools;

/// <summary>Um período (<c>dataInicio</c> e <c>dataFim</c>) dentro dos argumentos de uma ferramenta.</summary>
public sealed class AssistantPeriodArgument : IAssistantPeriodArguments
{
    [JsonPropertyName("dataInicio")]
    public string? StartDate { get; set; }

    [JsonPropertyName("dataFim")]
    public string? EndDate { get; set; }
}

/// <summary>Argumentos de <c>comparar_periodos</c>, com os nomes em português do schema.</summary>
public sealed class ComparePeriodsToolArguments
{
    /// <summary>Período base (normalmente o mais antigo).</summary>
    [JsonPropertyName("periodoA")]
    public AssistantPeriodArgument? PeriodA { get; set; }

    /// <summary>Período comparado com o base.</summary>
    [JsonPropertyName("periodoB")]
    public AssistantPeriodArgument? PeriodB { get; set; }

    /// <summary>Nome (ou id) da categoria; vazio para comparar o total e todas as categorias.</summary>
    [JsonPropertyName("categoria")]
    public string? Category { get; set; }

    /// <summary><c>conta</c> ou <c>cartao</c>; vazio para os dois.</summary>
    [JsonPropertyName("tipo")]
    public string? Source { get; set; }

    /// <summary><c>despesa</c> (padrão) ou <c>receita</c>.</summary>
    [JsonPropertyName("movimento")]
    public string? Direction { get; set; }
}

/// <summary>
/// <c>comparar_periodos</c>: compara dois períodos com o mesmo cálculo de <c>resumo_por_categoria</c>
/// (<see cref="CategorySummaryTool.Summarize"/>) e devolve os dois totais, a diferença absoluta e a
/// percentual, no geral e por categoria.
/// </summary>
public class ComparePeriodsTool : AssistantTool<ComparePeriodsToolArguments>
{
    public const string ToolName = "comparar_periodos";

    /// <summary>Categorias detalhadas no texto ao modelo; as demais são resumidas em uma contagem.</summary>
    public const int MaxCategories = 15;

    private readonly IUnitOfWork _unitOfWork;
    private readonly TimeProvider _timeProvider;

    public ComparePeriodsTool(
        IUnitOfWork unitOfWork,
        TimeProvider timeProvider,
        IValidator<ComparePeriodsToolArguments> validator)
        : base(validator)
    {
        _unitOfWork = unitOfWork;
        _timeProvider = timeProvider;
    }

    public override string Name => ToolName;

    public override string Description =>
        "Compara as despesas (ou as receitas) de dois períodos: devolve o total de cada um, a diferença " +
        "(periodoB menos periodoA) em valor e em percentual e a mesma comparação por categoria, das " +
        "maiores variações para as menores. Usa as mesmas regras da página de Relatórios. Use periodoA " +
        "para o período de referência (normalmente o mais antigo) e periodoB para o comparado, em perguntas " +
        "como \"gastei mais em outubro ou em setembro\", \"quanto meus gastos com mercado subiram em " +
        "relação ao mês passado\" ou \"compare este ano com o ano passado\". Para um único período, use " +
        "resumo_por_categoria.";

    protected override string InputSchemaJson => """
        {
          "type": "object",
          "properties": {
            "periodoA": {
              "type": "object",
              "description": "Período de referência. Cada período tem no máximo 24 meses.",
              "properties": {
                "dataInicio": { "type": "string", "format": "date", "description": "Primeiro dia, no formato AAAA-MM-DD." },
                "dataFim": { "type": "string", "format": "date", "description": "Último dia, no formato AAAA-MM-DD." }
              },
              "required": ["dataInicio", "dataFim"],
              "additionalProperties": false
            },
            "periodoB": {
              "type": "object",
              "description": "Período comparado com o de referência.",
              "properties": {
                "dataInicio": { "type": "string", "format": "date", "description": "Primeiro dia, no formato AAAA-MM-DD." },
                "dataFim": { "type": "string", "format": "date", "description": "Último dia, no formato AAAA-MM-DD." }
              },
              "required": ["dataInicio", "dataFim"],
              "additionalProperties": false
            },
            "categoria": { "type": "string", "description": "Nome da categoria do usuário (ex.: Alimentação) ou \"Sem categoria\". Omita para comparar o total e todas as categorias." },
            "tipo": { "type": "string", "enum": ["conta", "cartao"], "description": "Origem: conta bancária ou cartão de crédito. Omita para as duas." },
            "movimento": { "type": "string", "enum": ["despesa", "receita"], "description": "Comparar despesas ou receitas. Padrão: despesa." }
          },
          "required": ["periodoA", "periodoB"],
          "additionalProperties": false
        }
        """;

    protected override string DefaultStatusLabel => "Comparando seus gastos entre dois períodos...";

    protected override string GetStatusLabel(ComparePeriodsToolArguments arguments)
    {
        var subject = arguments.Direction == AssistantToolArgumentValues.DirectionIncome ? "suas receitas" : "seus gastos";
        return TryLabel(arguments.PeriodA, out var labelA) && TryLabel(arguments.PeriodB, out var labelB)
            ? $"Comparando {subject} de {labelA} e {labelB}..."
            : $"Comparando {subject} entre dois períodos...";
    }

    protected override async Task<AssistantToolResult> ExecuteAsync(
        ToolContext context,
        ComparePeriodsToolArguments arguments,
        CancellationToken cancellationToken)
    {
        var today = AssistantToolFormat.TodayInBrazil(_timeProvider);
        var periodA = ResolvePeriod(arguments.PeriodA!, today);
        var periodB = ResolvePeriod(arguments.PeriodB!, today);
        var isIncome = AssistantToolArgumentValues.ParseDirection(arguments.Direction) == AssistantDirection.Income;
        var source = AssistantToolArgumentValues.ParseSource(arguments.Source);

        var ledgerA = await AssistantLedger.LoadAsync(_unitOfWork, context.UserId, periodA.Start, periodA.End);
        var ledgerB = await AssistantLedger.LoadAsync(_unitOfWork, context.UserId, periodB.Start, periodB.End);

        IReadOnlySet<string>? categoryKeys = null;
        if (!string.IsNullOrWhiteSpace(arguments.Category))
        {
            if (!ledgerA.TryResolveCategoryFilter(arguments.Category, out var keys, out var error))
                return AssistantToolResult.Error(AssistantToolErrorCodes.NotFound, error);
            categoryKeys = keys;
        }

        var entriesA = Filter(ledgerA, isIncome, source, categoryKeys);
        var entriesB = Filter(ledgerB, isIncome, source, categoryKeys);
        var totalsA = CategorySummaryTool.Summarize(ledgerA, entriesA).ToDictionary(category => category.CategoryId);
        var totalsB = CategorySummaryTool.Summarize(ledgerB, entriesB).ToDictionary(category => category.CategoryId);

        var totalA = totalsA.Values.Sum(category => category.Total);
        var totalB = totalsB.Values.Sum(category => category.Total);

        var comparisons = totalsA.Keys.Union(totalsB.Keys)
            .Select(key =>
            {
                var a = totalsA.TryGetValue(key, out var inA) ? inA.Total : 0m;
                var b = totalsB.TryGetValue(key, out var inB) ? inB.Total : 0m;
                var name = inB?.Name ?? inA!.Name;
                return new CategoryComparison(key, name, a, b, b - a, Percentage(a, b));
            })
            .OrderByDescending(comparison => Math.Abs(comparison.Difference))
            .ThenByDescending(comparison => Math.Max(comparison.TotalA, comparison.TotalB))
            .ThenBy(comparison => comparison.Name, StringComparer.CurrentCulture)
            .ToList();

        var detailed = comparisons.Take(MaxCategories).ToList();
        var otherCurrencies = ledgerA.OtherCurrencyEntriesCount + ledgerB.OtherCurrencyEntriesCount;

        var modelContent = AssistantToolJson.Serialize(new
        {
            moeda = ledgerA.Currency,
            movimento = isIncome ? AssistantToolArgumentValues.DirectionIncome : AssistantToolArgumentValues.DirectionExpense,
            categoriaFiltrada = categoryKeys is null ? null : detailed.FirstOrDefault()?.Name ?? arguments.Category!.Trim(),
            periodoA = new
            {
                inicio = AssistantToolFormat.Date(periodA.Start),
                fim = AssistantToolFormat.Date(periodA.End),
                total = totalA,
                quantidadeLancamentos = entriesA.Count
            },
            periodoB = new
            {
                inicio = AssistantToolFormat.Date(periodB.Start),
                fim = AssistantToolFormat.Date(periodB.End),
                total = totalB,
                quantidadeLancamentos = entriesB.Count
            },
            diferenca = totalB - totalA,
            percentual = Percentage(totalA, totalB),
            categorias = categoryKeys is null
                ? detailed.Select(comparison => new
                {
                    categoria = comparison.Name,
                    totalA = comparison.TotalA,
                    totalB = comparison.TotalB,
                    diferenca = comparison.Difference,
                    percentual = comparison.Percentage
                })
                : null,
            outrasCategorias = categoryKeys is null && comparisons.Count > detailed.Count ? comparisons.Count - detailed.Count : (int?)null,
            observacao = totalA == 0 ? "percentual nulo: o periodoA não tem valores para comparar." : null,
            lancamentosEmOutrasMoedasIgnorados = otherCurrencies > 0 ? otherCurrencies : (int?)null
        });

        var display = new AssistantDisplayBlock
        {
            ToolName = ToolName,
            Title = $"{(isIncome ? "Receitas" : "Despesas")}: {periodA.Label} × {periodB.Label}",
            Columns =
            [
                new AssistantDisplayColumn { Key = "category", Label = "Categoria" },
                new AssistantDisplayColumn { Key = "periodA", Label = periodA.Label, Kind = "money" },
                new AssistantDisplayColumn { Key = "periodB", Label = periodB.Label, Kind = "money" },
                new AssistantDisplayColumn { Key = "difference", Label = "Diferença", Kind = "money" },
                new AssistantDisplayColumn { Key = "percentage", Label = "%", Kind = "number" }
            ],
            Rows = [Row("Total", totalA, totalB)]
        };
        if (categoryKeys is null)
        {
            display.Rows.AddRange(detailed
                .Take(AssistantToolLimits.MaxDisplayRows - 1)
                .Select(comparison => Row(comparison.Name, comparison.TotalA, comparison.TotalB)));
        }

        // Dois períodos não cabem nos filtros de data da página de transações: a fonte só traz a contagem
        var singleCategory = categoryKeys is { Count: 1 } && !categoryKeys.Contains(AssistantLedger.UncategorizedId)
            ? categoryKeys.First()
            : null;
        var displaySource = new AssistantDisplaySource
        {
            ItemCount = entriesA.Count + entriesB.Count,
            CategoryId = singleCategory,
            TransactionType = source == ReportEntrySource.Account ? (isIncome ? "Income" : "Expense") : null,
            Tab = AssistantToolArgumentValues.ToTab(source)
        };

        var summary = $"A {AssistantToolFormat.Money(totalA)} ({entriesA.Count}); B {AssistantToolFormat.Money(totalB)} ({entriesB.Count}); " +
                      $"diferença {AssistantToolFormat.Money(totalB - totalA)}";
        return AssistantToolResult.Success(modelContent, summary, display, displaySource);
    }

    private static List<AssistantLedgerEntry> Filter(
        AssistantLedger ledger,
        bool isIncome,
        ReportEntrySource? source,
        IReadOnlySet<string>? categoryKeys)
        => ledger.PrimaryCurrencyEntries
            .Where(item => item.Entry.IsIncome == isIncome)
            .Where(item => source is null || item.Entry.Source == source)
            .Where(item => categoryKeys is null || categoryKeys.Contains(ledger.ResolveCategoryKey(item.Entry.CategoryId)))
            .ToList();

    /// <summary>Variação percentual de A para B; nula quando A é zero (não há base de comparação).</summary>
    internal static decimal? Percentage(decimal totalA, decimal totalB)
        => totalA == 0 ? null : Math.Round((totalB - totalA) / totalA * 100, 2);

    private static Dictionary<string, string?> Row(string name, decimal totalA, decimal totalB)
    {
        var percentage = Percentage(totalA, totalB);
        return new Dictionary<string, string?>
        {
            ["category"] = name,
            ["periodA"] = AssistantToolFormat.Money(totalA),
            ["periodB"] = AssistantToolFormat.Money(totalB),
            ["difference"] = AssistantToolFormat.Money(totalB - totalA),
            ["percentage"] = percentage is null ? null : AssistantToolFormat.Money(percentage.Value)
        };
    }

    private static AssistantPeriod ResolvePeriod(AssistantPeriodArgument argument, DateTime today)
    {
        AssistantToolFormat.TryParseDate(argument.StartDate, out var start);
        AssistantToolFormat.TryParseDate(argument.EndDate, out var end);
        return AssistantPeriod.Resolve(start, end, today);
    }

    private static bool TryLabel(AssistantPeriodArgument? argument, out string label)
    {
        label = string.Empty;
        if (argument is null
            || !AssistantToolFormat.TryParseDate(argument.StartDate, out var start)
            || !AssistantToolFormat.TryParseDate(argument.EndDate, out var end))
            return false;

        label = AssistantToolFormat.PeriodLabel(start, end);
        return true;
    }

    internal sealed record CategoryComparison(
        string CategoryId,
        string Name,
        decimal TotalA,
        decimal TotalB,
        decimal Difference,
        decimal? Percentage);
}
