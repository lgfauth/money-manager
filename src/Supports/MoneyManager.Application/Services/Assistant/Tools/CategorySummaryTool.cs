using System.Text.Json.Serialization;
using FluentValidation;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Interfaces;

namespace MoneyManager.Application.Services.Assistant.Tools;

/// <summary>Argumentos de <c>resumo_por_categoria</c>, com os nomes em português do schema.</summary>
public sealed class CategorySummaryToolArguments : IAssistantPeriodArguments
{
    [JsonPropertyName("dataInicio")]
    public string? StartDate { get; set; }

    [JsonPropertyName("dataFim")]
    public string? EndDate { get; set; }

    /// <summary><c>conta</c> ou <c>cartao</c>; vazio para os dois.</summary>
    [JsonPropertyName("tipo")]
    public string? Source { get; set; }

    /// <summary><c>despesa</c> (padrão) ou <c>receita</c>.</summary>
    [JsonPropertyName("movimento")]
    public string? Direction { get; set; }

    [JsonPropertyName("top")]
    public int? Top { get; set; }
}

/// <summary>
/// <c>resumo_por_categoria</c>: totais por categoria de um período, com as mesmas regras e os
/// mesmos valores da página de Relatórios em regime de competência.
/// </summary>
public class CategorySummaryTool : AssistantTool<CategorySummaryToolArguments>
{
    public const string ToolName = "resumo_por_categoria";
    public const int DefaultTop = 10;
    public const int MaxTop = 20;

    private readonly IUnitOfWork _unitOfWork;
    private readonly TimeProvider _timeProvider;

    public CategorySummaryTool(
        IUnitOfWork unitOfWork,
        TimeProvider timeProvider,
        IValidator<CategorySummaryToolArguments> validator)
        : base(validator)
    {
        _unitOfWork = unitOfWork;
        _timeProvider = timeProvider;
    }

    public override string Name => ToolName;

    public override string Description =>
        "Soma as despesas (ou as receitas) de um período por categoria e devolve o total geral, o total " +
        "de cada categoria, o percentual e a quantidade de lançamentos, do maior para o menor. Os valores " +
        "são os mesmos da página de Relatórios: compras parceladas contam no mês de cada parcela, e " +
        "transferências entre contas do próprio usuário e pagamentos de fatura não entram. Use para " +
        "perguntas como \"quanto gastei este mês\", \"onde mais gastei em outubro\" ou \"quanto recebi no " +
        "ano\". Para listar lançamentos individuais, use buscar_transacoes.";

    protected override string InputSchemaJson => """
        {
          "type": "object",
          "properties": {
            "dataInicio": { "type": "string", "format": "date", "description": "Primeiro dia do período, no formato AAAA-MM-DD." },
            "dataFim": { "type": "string", "format": "date", "description": "Último dia do período, no formato AAAA-MM-DD. O período tem no máximo 24 meses." },
            "tipo": { "type": "string", "enum": ["conta", "cartao"], "description": "Origem: conta bancária ou cartão de crédito. Omita para as duas." },
            "movimento": { "type": "string", "enum": ["despesa", "receita"], "description": "Somar despesas ou receitas. Padrão: despesa." },
            "top": { "type": "integer", "minimum": 1, "maximum": 20, "description": "Quantidade de categorias detalhadas; as demais são somadas em \"outras\". Padrão: 10." }
          },
          "required": ["dataInicio", "dataFim"],
          "additionalProperties": false
        }
        """;

    protected override string DefaultStatusLabel => "Somando seus gastos por categoria...";

    protected override string GetStatusLabel(CategorySummaryToolArguments arguments)
    {
        var subject = arguments.Direction == AssistantToolArgumentValues.DirectionIncome ? "suas receitas" : "seus gastos";
        return AssistantToolFormat.TryParseDate(arguments.StartDate, out var start)
               && AssistantToolFormat.TryParseDate(arguments.EndDate, out var end)
            ? $"Somando {subject} por categoria de {AssistantToolFormat.PeriodLabel(start, end)}..."
            : $"Somando {subject} por categoria...";
    }

    protected override async Task<AssistantToolResult> ExecuteAsync(
        ToolContext context,
        CategorySummaryToolArguments arguments,
        CancellationToken cancellationToken)
    {
        AssistantToolFormat.TryParseDate(arguments.StartDate, out var start);
        AssistantToolFormat.TryParseDate(arguments.EndDate, out var end);
        var period = AssistantPeriod.Resolve(start, end, AssistantToolFormat.TodayInBrazil(_timeProvider));
        var isIncome = AssistantToolArgumentValues.ParseDirection(arguments.Direction) == AssistantDirection.Income;
        var source = AssistantToolArgumentValues.ParseSource(arguments.Source);

        var ledger = await AssistantLedger.LoadAsync(_unitOfWork, context.UserId, period.Start, period.End);
        var entries = ledger.PrimaryCurrencyEntries
            .Where(item => item.Entry.IsIncome == isIncome)
            .Where(item => source is null || item.Entry.Source == source)
            .ToList();

        var categories = Summarize(ledger, entries);
        var grandTotal = categories.Sum(category => category.Total);
        var top = arguments.Top ?? DefaultTop;
        var detailed = categories.Take(top).ToList();
        var others = categories.Skip(top).ToList();

        var modelContent = AssistantToolJson.Serialize(new
        {
            periodo = new { inicio = AssistantToolFormat.Date(period.Start), fim = AssistantToolFormat.Date(period.End) },
            moeda = ledger.Currency,
            movimento = isIncome ? AssistantToolArgumentValues.DirectionIncome : AssistantToolArgumentValues.DirectionExpense,
            total = grandTotal,
            quantidadeLancamentos = entries.Count,
            categorias = detailed.Select(category => new
            {
                categoria = category.Name,
                total = category.Total,
                percentual = category.Percentage,
                quantidade = category.Count
            }),
            outras = others.Count > 0
                ? new { quantidadeCategorias = others.Count, total = others.Sum(category => category.Total) }
                : null,
            lancamentosEmOutrasMoedasIgnorados = ledger.OtherCurrencyEntriesCount > 0 ? ledger.OtherCurrencyEntriesCount : (int?)null
        });

        var display = new AssistantDisplayBlock
        {
            ToolName = ToolName,
            Title = $"{(isIncome ? "Receitas" : "Despesas")} por categoria — {period.Label}",
            Columns =
            [
                new AssistantDisplayColumn { Key = "category", Label = "Categoria" },
                new AssistantDisplayColumn { Key = "total", Label = "Total", Kind = "money" },
                new AssistantDisplayColumn { Key = "percentage", Label = "%", Kind = "number" },
                new AssistantDisplayColumn { Key = "count", Label = "Lançamentos", Kind = "number" }
            ],
            Rows = detailed
                .Take(AssistantToolLimits.MaxDisplayRows)
                .Select(category => new Dictionary<string, string?>
                {
                    ["category"] = category.Name,
                    ["total"] = AssistantToolFormat.Money(category.Total),
                    ["percentage"] = AssistantToolFormat.Money(category.Percentage),
                    ["count"] = category.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)
                })
                .ToList()
        };

        var displaySource = new AssistantDisplaySource
        {
            ItemCount = entries.Count,
            StartDate = period.Start,
            EndDate = period.End,
            TransactionType = source == ReportEntrySource.Account ? (isIncome ? "Income" : "Expense") : null,
            Tab = AssistantToolArgumentValues.ToTab(source)
        };

        var summary = $"{categories.Count} categorias; {entries.Count} lançamentos; total {AssistantToolFormat.Money(grandTotal)}";
        return AssistantToolResult.Success(modelContent, summary, display, displaySource);
    }

    /// <summary>Mesmo agrupamento da página de Relatórios: categoria inexistente vira "Sem categoria".</summary>
    internal static List<CategoryTotal> Summarize(AssistantLedger ledger, IReadOnlyCollection<AssistantLedgerEntry> entries)
    {
        var groups = entries
            .GroupBy(item => ledger.ResolveCategoryKey(item.Entry.CategoryId))
            .Select(group => new { Key = group.Key, Total = group.Sum(item => item.Entry.Amount), Count = group.Count() })
            .ToList();
        var grandTotal = groups.Sum(group => group.Total);

        return groups
            .Where(group => group.Total != 0)
            .Select(group => new CategoryTotal(
                group.Key,
                ledger.ResolveCategoryName(group.Key),
                group.Total,
                grandTotal > 0 ? Math.Round(group.Total / grandTotal * 100, 2) : 0,
                group.Count))
            .OrderByDescending(category => category.Total)
            .ThenBy(category => category.Name, StringComparer.CurrentCulture)
            .ToList();
    }

    internal sealed record CategoryTotal(string CategoryId, string Name, decimal Total, decimal Percentage, int Count);
}
