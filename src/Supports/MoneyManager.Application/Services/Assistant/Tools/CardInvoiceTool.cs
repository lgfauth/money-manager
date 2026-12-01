using System.Text.Json.Serialization;
using FluentValidation;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Interfaces;

namespace MoneyManager.Application.Services.Assistant.Tools;

/// <summary>Argumentos de <c>fatura_cartao</c>, com os nomes em português do schema.</summary>
public sealed class CardInvoiceToolArguments
{
    /// <summary>Nome ou parte do nome do cartão; vazio para todos os cartões.</summary>
    [JsonPropertyName("cartao")]
    public string? Card { get; set; }

    /// <summary>Mês de referência da fatura, no formato AAAA-MM; vazio para a fatura aberta.</summary>
    [JsonPropertyName("mesReferencia")]
    public string? ReferenceMonth { get; set; }
}

/// <summary>
/// <c>fatura_cartao</c>: valor, fechamento, vencimento e situação da fatura de cada cartão (a aberta,
/// ou a de um mês de referência). Só lê: não cria fatura nem atualiza status, ao contrário das
/// telas de cartão, que abrem a fatura do mês quando ela ainda não existe.
/// </summary>
public class CardInvoiceTool : AssistantTool<CardInvoiceToolArguments>
{
    public const string ToolName = "fatura_cartao";
    public const int MaxCardNameLength = 60;

    private readonly IUnitOfWork _unitOfWork;
    private readonly TimeProvider _timeProvider;

    public CardInvoiceTool(
        IUnitOfWork unitOfWork,
        TimeProvider timeProvider,
        IValidator<CardInvoiceToolArguments> validator)
        : base(validator)
    {
        _unitOfWork = unitOfWork;
        _timeProvider = timeProvider;
    }

    public override string Name => ToolName;

    public override string Description =>
        "Devolve a fatura de cartão de crédito do usuário: valor, data de fechamento, vencimento e situação " +
        "(aberta, fechada, paga, vencida ou futura). Sem mesReferencia, devolve a fatura aberta (a que " +
        "recebe as compras de agora); com mesReferencia, a fatura daquele mês. Sem cartao, devolve a de " +
        "cada cartão e o total. Use para perguntas como \"quanto está minha fatura\", \"quando vence o " +
        "cartão Nubank\" ou \"quanto veio a fatura de outubro\". Para as compras da fatura, use " +
        "buscar_transacoes com tipo cartao.";

    protected override string InputSchemaJson => """
        {
          "type": "object",
          "properties": {
            "cartao": { "type": "string", "description": "Nome ou parte do nome do cartão (ex.: Nubank). Omita para todos os cartões." },
            "mesReferencia": { "type": "string", "pattern": "^[0-9]{4}-(0[1-9]|1[0-2])$", "description": "Mês de referência da fatura, no formato AAAA-MM (ex.: 2026-10 para a fatura de outubro). Omita para a fatura aberta." }
          },
          "additionalProperties": false
        }
        """;

    protected override string DefaultStatusLabel => "Consultando as faturas dos seus cartões...";

    protected override string GetStatusLabel(CardInvoiceToolArguments arguments)
        => string.IsNullOrWhiteSpace(arguments.Card)
            ? DefaultStatusLabel
            : $"Consultando a fatura do cartão {AssistantToolFormat.Truncate(arguments.Card, 30)}...";

    protected override async Task<AssistantToolResult> ExecuteAsync(
        ToolContext context,
        CardInvoiceToolArguments arguments,
        CancellationToken cancellationToken)
    {
        var cards = (await _unitOfWork.CreditCards.GetByUserAsync(context.UserId))
            .Where(card => card.UserId == context.UserId && !card.IsDeleted)
            .OrderBy(card => card.Name, StringComparer.CurrentCulture)
            .ToList();

        if (cards.Count == 0)
        {
            return AssistantToolResult.Success(
                AssistantToolJson.Serialize(new { quantidadeCartoes = 0, mensagem = "O usuário não tem cartões de crédito cadastrados." }),
                "0 cartões");
        }

        var selected = cards;
        if (!string.IsNullOrWhiteSpace(arguments.Card))
        {
            if (!TryResolveCard(cards, arguments.Card, out var match, out var error))
                return AssistantToolResult.Error(AssistantToolErrorCodes.NotFound, error);
            selected = [match];
        }

        var selectedIds = selected.Select(card => card.Id).ToHashSet();
        var invoices = (await _unitOfWork.CreditCardInvoices.GetByUserAsync(context.UserId))
            .Where(invoice => invoice.UserId == context.UserId && !invoice.IsDeleted && selectedIds.Contains(invoice.CreditCardId))
            .ToList();

        var today = AssistantToolFormat.TodayInBrazil(_timeProvider);
        var referenceMonth = arguments.ReferenceMonth?.Trim();
        var results = selected
            .Select(card => new CardInvoice(card, FindInvoice(card, invoices, referenceMonth, today)))
            .ToList();
        var found = results.Where(result => result.Invoice is not null).ToList();

        var totals = found
            .GroupBy(result => result.Card.Currency)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => new { moeda = group.Key, total = group.Sum(result => result.Invoice!.TotalAmount) })
            .ToList();

        var modelContent = AssistantToolJson.Serialize(new
        {
            consulta = string.IsNullOrEmpty(referenceMonth) ? "fatura aberta" : $"fatura de {referenceMonth}",
            faturas = results.Select(result => result.Invoice is null
                ? (object)new
                {
                    cartao = result.Card.Name,
                    encontrada = false,
                    mensagem = string.IsNullOrEmpty(referenceMonth)
                        ? "Nenhuma fatura aberta registrada para este cartão."
                        : $"Nenhuma fatura registrada para {referenceMonth}."
                }
                : new
                {
                    cartao = result.Card.Name,
                    encontrada = true,
                    mesReferencia = result.Invoice.ReferenceMonth,
                    fechamento = AssistantToolFormat.Date(result.Invoice.ClosingDate),
                    vencimento = AssistantToolFormat.Date(result.Invoice.DueDate),
                    valor = result.Invoice.TotalAmount,
                    moeda = result.Card.Currency,
                    situacao = DescribeStatus(result.Invoice.Status),
                    valorPago = result.Invoice.PaidAmount,
                    pagaEm = result.Invoice.PaidAt is null ? null : AssistantToolFormat.Date(result.Invoice.PaidAt.Value)
                }),
            totalPorMoeda = found.Count > 1 ? totals : null
        });

        var display = new AssistantDisplayBlock
        {
            ToolName = ToolName,
            Title = string.IsNullOrEmpty(referenceMonth) ? "Faturas abertas" : $"Faturas de {MonthLabel(referenceMonth)}",
            Columns =
            [
                new AssistantDisplayColumn { Key = "card", Label = "Cartão" },
                new AssistantDisplayColumn { Key = "reference", Label = "Referência" },
                new AssistantDisplayColumn { Key = "dueDate", Label = "Vencimento", Kind = "date" },
                new AssistantDisplayColumn { Key = "amount", Label = "Valor", Kind = "money" },
                new AssistantDisplayColumn { Key = "status", Label = "Situação" }
            ],
            Rows = found
                .Take(AssistantToolLimits.MaxDisplayRows)
                .Select(result => new Dictionary<string, string?>
                {
                    ["card"] = result.Card.Name,
                    ["reference"] = MonthLabel(result.Invoice!.ReferenceMonth),
                    ["dueDate"] = AssistantToolFormat.Date(result.Invoice.DueDate),
                    ["amount"] = AssistantToolFormat.Money(result.Invoice.TotalAmount),
                    ["status"] = DescribeStatus(result.Invoice.Status)
                })
                .ToList()
        };

        // A fatura não vem de lançamentos somados pelo assistente: sem fonte, como em saldo_contas
        var summary = $"{found.Count} de {results.Count} faturas; total {string.Join(", ", totals.Select(total => $"{total.moeda} {AssistantToolFormat.Money(total.total)}"))}";
        return AssistantToolResult.Success(modelContent, summary, found.Count > 0 ? display : null);
    }

    /// <summary>
    /// Fatura de um mês de referência ou, sem mês, a aberta: a de status aberta mais antiga (mesma
    /// escolha das telas de cartão) ou, se o status ainda não foi atualizado, a do mês que recebe as
    /// compras de hoje.
    /// </summary>
    private static CreditCardInvoice? FindInvoice(
        CreditCard card,
        IReadOnlyCollection<CreditCardInvoice> invoices,
        string? referenceMonth,
        DateTime today)
    {
        var cardInvoices = invoices.Where(invoice => invoice.CreditCardId == card.Id).ToList();

        if (!string.IsNullOrEmpty(referenceMonth))
            return cardInvoices.FirstOrDefault(invoice => invoice.ReferenceMonth == referenceMonth);

        return cardInvoices
                   .Where(invoice => invoice.Status == InvoiceStatus.Open)
                   .OrderBy(invoice => invoice.ReferenceMonth, StringComparer.Ordinal)
                   .FirstOrDefault()
               ?? cardInvoices.FirstOrDefault(invoice =>
                   invoice.ReferenceMonth == CreditCardDateUtils.ReferenceMonthForPurchaseDate(today, card.ClosingDay));
    }

    /// <summary>
    /// Cartão pelo nome, sem diferenciar acentos e maiúsculas: nome igual ou, se não houver, que
    /// contém o texto. Nenhum ou mais de um devolve a mensagem com a lista de cartões do usuário.
    /// </summary>
    private static bool TryResolveCard(IReadOnlyList<CreditCard> cards, string input, out CreditCard match, out string error)
    {
        match = null!;
        error = string.Empty;
        var normalized = InvoiceImportText.Normalize(input);

        var matches = cards.Where(card => InvoiceImportText.Normalize(card.Name) == normalized).ToList();
        if (matches.Count == 0)
            matches = cards.Where(card => InvoiceImportText.Normalize(card.Name).Contains(normalized, StringComparison.Ordinal)).ToList();

        if (matches.Count == 1)
        {
            match = matches[0];
            return true;
        }

        var label = AssistantToolFormat.Truncate(input, 40);
        error = matches.Count == 0
            ? $"Cartão \"{label}\" não encontrado. Cartões do usuário: {string.Join(", ", cards.Select(card => card.Name))}."
            : $"Cartão \"{label}\" é ambíguo. Use um destes nomes: {string.Join(", ", matches.Select(card => card.Name))}.";
        return false;
    }

    internal static string DescribeStatus(InvoiceStatus status) => status switch
    {
        InvoiceStatus.Pending => "futura",
        InvoiceStatus.Open => "aberta",
        InvoiceStatus.Closed => "fechada",
        InvoiceStatus.Paid => "paga",
        InvoiceStatus.Overdue => "vencida",
        _ => status.ToString()
    };

    /// <summary>"2026-10" → "10/2026".</summary>
    private static string MonthLabel(string referenceMonth)
    {
        var parts = referenceMonth.Split('-');
        return parts.Length == 2 ? $"{parts[1]}/{parts[0]}" : referenceMonth;
    }

    private sealed record CardInvoice(CreditCard Card, CreditCardInvoice? Invoice);
}
