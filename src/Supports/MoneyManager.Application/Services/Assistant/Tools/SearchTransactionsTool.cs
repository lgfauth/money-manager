using System.Text.Json.Serialization;
using FluentValidation;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Interfaces;

namespace MoneyManager.Application.Services.Assistant.Tools;

/// <summary>Argumentos de <c>buscar_transacoes</c>, com os nomes em português do schema.</summary>
public sealed class SearchTransactionsToolArguments : IAssistantPeriodArguments
{
    [JsonPropertyName("dataInicio")]
    public string? StartDate { get; set; }

    [JsonPropertyName("dataFim")]
    public string? EndDate { get; set; }

    [JsonPropertyName("categoria")]
    public string? Category { get; set; }

    [JsonPropertyName("texto")]
    public string? Text { get; set; }

    /// <summary><c>conta</c> ou <c>cartao</c>; vazio para os dois.</summary>
    [JsonPropertyName("tipo")]
    public string? Source { get; set; }

    /// <summary><c>despesa</c> ou <c>receita</c>; vazio para os dois.</summary>
    [JsonPropertyName("movimento")]
    public string? Direction { get; set; }

    [JsonPropertyName("ordenarPor")]
    public string? SortBy { get; set; }

    [JsonPropertyName("limite")]
    public int? Limit { get; set; }
}

/// <summary>
/// <c>buscar_transacoes</c>: lista transações de conta e compras de cartão de um período, com
/// filtros, e devolve os totais de tudo o que foi encontrado (não só dos itens listados).
/// </summary>
public class SearchTransactionsTool : AssistantTool<SearchTransactionsToolArguments>
{
    public const string ToolName = "buscar_transacoes";
    public const int DefaultLimit = 20;

    private readonly IUnitOfWork _unitOfWork;
    private readonly TimeProvider _timeProvider;

    public SearchTransactionsTool(
        IUnitOfWork unitOfWork,
        TimeProvider timeProvider,
        IValidator<SearchTransactionsToolArguments> validator)
        : base(validator)
    {
        _unitOfWork = unitOfWork;
        _timeProvider = timeProvider;
    }

    public override string Name => ToolName;

    public override string Description =>
        "Lista transações de conta bancária e compras de cartão de crédito de um período, com filtros " +
        "opcionais por categoria, texto da descrição, origem (conta ou cartão) e movimento (despesa ou " +
        "receita). Devolve os itens e os totais de despesas e receitas de tudo o que foi encontrado. " +
        "Use para perguntas como \"quanto gastei no iFood em outubro\", \"quais foram minhas maiores " +
        "compras do mês\" ou \"mostre as transações de mercado da semana passada\". Compras parceladas " +
        "aparecem no mês de cada parcela. Transferências entre contas do próprio usuário e pagamentos de " +
        "fatura não entram. Para totais por categoria, prefira resumo_por_categoria. Cada item traz o id " +
        "usado por propor_recategorizacao.";

    protected override string InputSchemaJson => """
        {
          "type": "object",
          "properties": {
            "dataInicio": { "type": "string", "format": "date", "description": "Primeiro dia do período, no formato AAAA-MM-DD." },
            "dataFim": { "type": "string", "format": "date", "description": "Último dia do período, no formato AAAA-MM-DD. O período tem no máximo 24 meses." },
            "categoria": { "type": "string", "description": "Nome da categoria do usuário (ex.: Alimentação) ou \"Sem categoria\". Omita para todas." },
            "texto": { "type": "string", "description": "Trecho da descrição do lançamento (ex.: uber, ifood). Não diferencia maiúsculas nem acentos." },
            "tipo": { "type": "string", "enum": ["conta", "cartao"], "description": "Origem: conta bancária ou cartão de crédito. Omita para as duas." },
            "movimento": { "type": "string", "enum": ["despesa", "receita"], "description": "Só despesas ou só receitas. Omita para as duas." },
            "ordenarPor": { "type": "string", "enum": ["data_desc", "data_asc", "valor_desc", "valor_asc"], "description": "Ordem dos itens. Padrão: data_desc. Use valor_desc para os maiores valores." },
            "limite": { "type": "integer", "minimum": 1, "maximum": 50, "description": "Quantidade máxima de itens listados. Padrão: 20. Os totais consideram todos os encontrados." }
          },
          "required": ["dataInicio", "dataFim"],
          "additionalProperties": false
        }
        """;

    protected override string DefaultStatusLabel => "Consultando suas transações...";

    protected override string GetStatusLabel(SearchTransactionsToolArguments arguments)
        => AssistantToolFormat.TryParseDate(arguments.StartDate, out var start)
           && AssistantToolFormat.TryParseDate(arguments.EndDate, out var end)
            ? $"Consultando suas transações de {AssistantToolFormat.PeriodLabel(start, end)}..."
            : DefaultStatusLabel;

    protected override async Task<AssistantToolResult> ExecuteAsync(
        ToolContext context,
        SearchTransactionsToolArguments arguments,
        CancellationToken cancellationToken)
    {
        AssistantToolFormat.TryParseDate(arguments.StartDate, out var start);
        AssistantToolFormat.TryParseDate(arguments.EndDate, out var end);
        var period = AssistantPeriod.Resolve(start, end, AssistantToolFormat.TodayInBrazil(_timeProvider));

        var ledger = await AssistantLedger.LoadAsync(_unitOfWork, context.UserId, period.Start, period.End);
        var entries = ledger.PrimaryCurrencyEntries;

        IReadOnlySet<string>? categoryKeys = null;
        if (!string.IsNullOrWhiteSpace(arguments.Category))
        {
            if (!ledger.TryResolveCategoryFilter(arguments.Category, out var keys, out var error))
                return AssistantToolResult.Error(AssistantToolErrorCodes.NotFound, error);

            categoryKeys = keys;
            entries = entries.Where(item => keys.Contains(ledger.ResolveCategoryKey(item.Entry.CategoryId)));
        }

        var source = AssistantToolArgumentValues.ParseSource(arguments.Source);
        if (source is not null)
            entries = entries.Where(item => item.Entry.Source == source);

        var direction = AssistantToolArgumentValues.ParseDirection(arguments.Direction);
        if (direction is not null)
            entries = entries.Where(item => item.Entry.IsIncome == (direction == AssistantDirection.Income));

        if (!string.IsNullOrWhiteSpace(arguments.Text))
        {
            var text = InvoiceImportText.Normalize(arguments.Text);
            entries = entries.Where(item => InvoiceImportText.Normalize(item.Entry.Description).Contains(text, StringComparison.Ordinal));
        }

        var matches = Sort(entries, arguments.SortBy).ToList();
        var limit = arguments.Limit ?? DefaultLimit;
        var listed = matches.Take(limit).ToList();
        var totalExpense = matches.Where(item => !item.Entry.IsIncome).Sum(item => item.Entry.Amount);
        var totalIncome = matches.Where(item => item.Entry.IsIncome).Sum(item => item.Entry.Amount);

        var modelContent = AssistantToolJson.Serialize(new
        {
            periodo = new { inicio = AssistantToolFormat.Date(period.Start), fim = AssistantToolFormat.Date(period.End) },
            moeda = ledger.Currency,
            quantidadeEncontrada = matches.Count,
            totalDespesas = totalExpense,
            totalReceitas = totalIncome,
            itens = listed.Select(item => new
            {
                id = item.Id,
                data = AssistantToolFormat.Date(item.Entry.Date),
                descricao = AssistantToolFormat.Truncate(item.Entry.Description, AssistantToolLimits.MaxDescriptionLength),
                valor = item.Entry.Amount,
                movimento = item.Entry.IsIncome ? "receita" : "despesa",
                categoria = ledger.ResolveCategoryName(item.Entry.CategoryId),
                origem = ledger.ResolveSourceName(item.Entry),
                parcela = item.Entry.InstallmentLabel
            }),
            itensNaoListados = matches.Count - listed.Count,
            lancamentosEmOutrasMoedasIgnorados = ledger.OtherCurrencyEntriesCount > 0 ? ledger.OtherCurrencyEntriesCount : (int?)null
        });

        var display = new AssistantDisplayBlock
        {
            ToolName = ToolName,
            Title = $"Transações de {period.Label}",
            Columns =
            [
                new AssistantDisplayColumn { Key = "date", Label = "Data", Kind = "date" },
                new AssistantDisplayColumn { Key = "description", Label = "Descrição" },
                new AssistantDisplayColumn { Key = "category", Label = "Categoria" },
                new AssistantDisplayColumn { Key = "source", Label = "Conta/cartão" },
                new AssistantDisplayColumn { Key = "amount", Label = "Valor", Kind = "money" }
            ],
            Rows = listed
                .Take(AssistantToolLimits.MaxDisplayRows)
                .Select(item => new Dictionary<string, string?>
                {
                    ["date"] = AssistantToolFormat.Date(item.Entry.Date),
                    ["description"] = AssistantToolFormat.Truncate(item.Entry.Description, AssistantToolLimits.MaxDescriptionLength),
                    ["category"] = ledger.ResolveCategoryName(item.Entry.CategoryId),
                    ["source"] = ledger.ResolveSourceName(item.Entry),
                    // Receita positiva e despesa negativa, como na lista de transações
                    ["amount"] = AssistantToolFormat.Money(item.Entry.IsIncome ? item.Entry.Amount : -item.Entry.Amount)
                })
                .ToList()
        };

        var displaySource = new AssistantDisplaySource
        {
            ItemCount = matches.Count,
            StartDate = period.Start,
            EndDate = period.End,
            CategoryId = categoryKeys is { Count: 1 } && !categoryKeys.Contains(AssistantLedger.UncategorizedId) ? categoryKeys.First() : null,
            TransactionType = source == ReportEntrySource.Account && direction is not null
                ? direction == AssistantDirection.Income ? "Income" : "Expense"
                : null,
            Tab = AssistantToolArgumentValues.ToTab(source),
            HasTextFilter = !string.IsNullOrWhiteSpace(arguments.Text)
        };

        var summary = $"{matches.Count} lançamentos; despesas {AssistantToolFormat.Money(totalExpense)}; receitas {AssistantToolFormat.Money(totalIncome)}";
        return AssistantToolResult.Success(modelContent, summary, display, displaySource);
    }

    private static IEnumerable<AssistantLedgerEntry> Sort(IEnumerable<AssistantLedgerEntry> entries, string? sortBy)
        => sortBy switch
        {
            "data_asc" => entries.OrderBy(item => item.Entry.Date).ThenBy(item => item.Id, StringComparer.Ordinal),
            "valor_desc" => entries.OrderByDescending(item => item.Entry.Amount).ThenByDescending(item => item.Entry.Date),
            "valor_asc" => entries.OrderBy(item => item.Entry.Amount).ThenByDescending(item => item.Entry.Date),
            _ => entries.OrderByDescending(item => item.Entry.Date).ThenBy(item => item.Id, StringComparer.Ordinal)
        };
}
