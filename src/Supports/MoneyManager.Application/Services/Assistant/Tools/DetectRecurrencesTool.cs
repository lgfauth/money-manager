using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;
using FluentValidation;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Interfaces;

namespace MoneyManager.Application.Services.Assistant.Tools;

/// <summary>Argumentos de <c>detectar_recorrencias</c>, com os nomes em português do schema.</summary>
public sealed class DetectRecurrencesToolArguments
{
    /// <summary>Meses completos analisados (2 a 12); padrão 3.</summary>
    [JsonPropertyName("meses")]
    public int? Months { get; set; }
}

/// <summary>
/// <c>detectar_recorrencias</c>: lançamentos que se repetem em todos os últimos <c>meses</c> meses
/// completos, agrupados pela descrição normalizada (<see cref="NormalizeDescription"/>), com valor
/// que varia até 10% em relação à mediana. Compras parceladas ficam de fora: cada parcela repete a
/// descrição e o valor, mas não é uma recorrência.
/// </summary>
public class DetectRecurrencesTool : AssistantTool<DetectRecurrencesToolArguments>
{
    public const string ToolName = "detectar_recorrencias";
    public const int DefaultMonths = 3;
    public const int MinMonths = 2;
    public const int MaxMonths = 12;

    /// <summary>Variação máxima de cada valor em relação à mediana do grupo.</summary>
    public const decimal AmountTolerance = 0.10m;

    private readonly IUnitOfWork _unitOfWork;
    private readonly TimeProvider _timeProvider;

    public DetectRecurrencesTool(
        IUnitOfWork unitOfWork,
        TimeProvider timeProvider,
        IValidator<DetectRecurrencesToolArguments> validator)
        : base(validator)
    {
        _unitOfWork = unitOfWork;
        _timeProvider = timeProvider;
    }

    public override string Name => ToolName;

    public override string Description =>
        "Encontra gastos e receitas recorrentes (assinaturas, contas fixas, salário): lançamentos com a " +
        "mesma descrição que aparecem em todos os últimos N meses completos, com valor parecido (variação " +
        "de até 10%). O mês atual, ainda incompleto, não entra. Compras parceladas não contam como " +
        "recorrência. Devolve descrição, valor médio, média mensal, meses em que apareceu e a conta ou o " +
        "cartão. Use para perguntas como \"quais assinaturas eu pago\" ou \"quais são meus gastos fixos\".";

    protected override string InputSchemaJson => """
        {
          "type": "object",
          "properties": {
            "meses": { "type": "integer", "minimum": 2, "maximum": 12, "description": "Quantidade de meses completos analisados, terminando no mês passado. Padrão: 3." }
          },
          "additionalProperties": false
        }
        """;

    protected override string DefaultStatusLabel => "Procurando seus gastos recorrentes...";

    protected override string GetStatusLabel(DetectRecurrencesToolArguments arguments)
        => $"Procurando gastos recorrentes nos últimos {arguments.Months ?? DefaultMonths} meses...";

    protected override async Task<AssistantToolResult> ExecuteAsync(
        ToolContext context,
        DetectRecurrencesToolArguments arguments,
        CancellationToken cancellationToken)
    {
        var months = arguments.Months ?? DefaultMonths;
        var today = AssistantToolFormat.TodayInBrazil(_timeProvider);
        var currentMonth = new DateTime(today.Year, today.Month, 1);
        var period = new AssistantPeriod(currentMonth.AddMonths(-months), currentMonth.AddDays(-1));

        var ledger = await AssistantLedger.LoadAsync(_unitOfWork, context.UserId, period.Start, period.End);
        var recurrences = Detect(ledger, months);

        var listed = recurrences.Take(AssistantToolLimits.MaxItems).ToList();
        var monthlyExpenses = recurrences.Where(item => !item.IsIncome).Sum(item => item.MonthlyAverage);
        var monthlyIncome = recurrences.Where(item => item.IsIncome).Sum(item => item.MonthlyAverage);
        var itemCount = recurrences.Sum(item => item.Count);

        var modelContent = AssistantToolJson.Serialize(new
        {
            periodo = new { inicio = AssistantToolFormat.Date(period.Start), fim = AssistantToolFormat.Date(period.End) },
            mesesAnalisados = months,
            moeda = ledger.Currency,
            quantidade = recurrences.Count,
            totalMensalDespesas = monthlyExpenses,
            totalMensalReceitas = monthlyIncome,
            recorrencias = listed.Select(item => new
            {
                descricao = item.Description,
                movimento = item.IsIncome ? AssistantToolArgumentValues.DirectionIncome : AssistantToolArgumentValues.DirectionExpense,
                valorMedio = item.AverageAmount,
                mediaMensal = item.MonthlyAverage,
                quantidade = item.Count,
                meses = item.Months,
                origem = item.SourceName,
                categoria = item.CategoryName,
                ultimaData = AssistantToolFormat.Date(item.LastDate)
            }),
            omitidas = recurrences.Count > listed.Count ? recurrences.Count - listed.Count : (int?)null,
            lancamentosEmOutrasMoedasIgnorados = ledger.OtherCurrencyEntriesCount > 0 ? ledger.OtherCurrencyEntriesCount : (int?)null
        });

        var display = new AssistantDisplayBlock
        {
            ToolName = ToolName,
            Title = $"Recorrências — {period.Label}",
            Columns =
            [
                new AssistantDisplayColumn { Key = "description", Label = "Descrição" },
                new AssistantDisplayColumn { Key = "monthlyAverage", Label = "Média mensal", Kind = "money" },
                new AssistantDisplayColumn { Key = "months", Label = "Meses", Kind = "number" },
                new AssistantDisplayColumn { Key = "source", Label = "Conta ou cartão" }
            ],
            Rows = listed
                .Take(AssistantToolLimits.MaxDisplayRows)
                .Select(item => new Dictionary<string, string?>
                {
                    ["description"] = item.Description,
                    ["monthlyAverage"] = AssistantToolFormat.Money(item.MonthlyAverage),
                    ["months"] = item.Months.Count.ToString(CultureInfo.InvariantCulture),
                    ["source"] = item.SourceName
                })
                .ToList()
        };

        var displaySource = new AssistantDisplaySource
        {
            ItemCount = itemCount,
            StartDate = period.Start,
            EndDate = period.End
        };

        var summary = $"{recurrences.Count} recorrências em {months} meses; {itemCount} lançamentos; despesas/mês {AssistantToolFormat.Money(monthlyExpenses)}";
        return AssistantToolResult.Success(modelContent, summary, recurrences.Count > 0 ? display : null, displaySource);
    }

    /// <summary>
    /// Grupos de mesma descrição normalizada e mesmo movimento que aparecem em pelo menos
    /// <paramref name="months"/> meses distintos e cujos valores ficam a até 10% da mediana.
    /// </summary>
    internal static List<Recurrence> Detect(AssistantLedger ledger, int months)
    {
        return ledger.PrimaryCurrencyEntries
            .Where(item => item.Entry.InstallmentLabel is null)
            .Select(item => (Item: item, Key: NormalizeDescription(item.Entry.Description)))
            .Where(pair => pair.Key.Length > 0)
            .GroupBy(pair => (pair.Key, pair.Item.Entry.IsIncome))
            .Select(group => group.Select(pair => pair.Item.Entry).OrderBy(entry => entry.Date).ToList())
            .Where(entries => entries.Select(MonthOf).Distinct().Count() >= months)
            .Where(entries => IsStable(entries.Select(entry => entry.Amount).ToList()))
            .Select(entries =>
            {
                var last = entries[^1];
                var total = entries.Sum(entry => entry.Amount);
                var mainSource = entries
                    .GroupBy(entry => (entry.Source, entry.SourceId))
                    .OrderByDescending(group => group.Count())
                    .ThenByDescending(group => group.Max(entry => entry.Date))
                    .First()
                    .First();

                return new Recurrence(
                    AssistantToolFormat.Truncate(last.Description, AssistantToolLimits.MaxDescriptionLength),
                    last.IsIncome,
                    Math.Round(total / entries.Count, 2),
                    Math.Round(total / months, 2),
                    entries.Count,
                    entries.Select(MonthOf).Distinct().Order(StringComparer.Ordinal).ToList(),
                    ledger.ResolveSourceName(mainSource),
                    ledger.ResolveCategoryName(last.CategoryId),
                    last.Date);
            })
            .OrderByDescending(item => item.MonthlyAverage)
            .ThenBy(item => item.Description, StringComparer.CurrentCulture)
            .ToList();
    }

    /// <summary>
    /// Descrição comparável: minúsculas, sem acentos, sem palavras com dígitos (datas, números de
    /// documento e códigos), sem pontuação e com espaços simples. "NETFLIX.COM 12/10" → "netflix com".
    /// </summary>
    public static string NormalizeDescription(string? description)
    {
        var normalized = InvoiceImportText.Normalize(description).ToLowerInvariant();
        var words = normalized
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(word => !word.Any(char.IsDigit));

        var builder = new StringBuilder(normalized.Length);
        foreach (var ch in string.Join(' ', words))
            builder.Append(char.IsLetter(ch) ? ch : ' ');

        return string.Join(' ', builder.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>Todos os valores a até <see cref="AmountTolerance"/> da mediana.</summary>
    internal static bool IsStable(IReadOnlyList<decimal> amounts)
    {
        if (amounts.Count == 0)
            return false;

        var sorted = amounts.Order().ToList();
        var middle = sorted.Count / 2;
        var median = sorted.Count % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2;
        if (median <= 0)
            return false;

        return amounts.All(amount => Math.Abs(amount - median) <= median * AmountTolerance);
    }

    private static string MonthOf(ReportEntry entry) => entry.Date.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    internal sealed record Recurrence(
        string Description,
        bool IsIncome,
        decimal AverageAmount,
        decimal MonthlyAverage,
        int Count,
        IReadOnlyList<string> Months,
        string SourceName,
        string CategoryName,
        DateTime LastDate);
}
