using System.Globalization;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Interfaces;

namespace MoneyManager.Application.Services.Assistant.Tools;

/// <summary><c>saldo_contas</c> não tem argumentos.</summary>
public sealed class AccountBalancesToolArguments;

/// <summary><c>saldo_contas</c>: saldo atual de cada conta ativa do usuário e o total por moeda.</summary>
public class AccountBalancesTool : AssistantTool<AccountBalancesToolArguments>
{
    public const string ToolName = "saldo_contas";

    private readonly IUnitOfWork _unitOfWork;

    public AccountBalancesTool(IUnitOfWork unitOfWork)
        : base(validator: null)
    {
        _unitOfWork = unitOfWork;
    }

    public override string Name => ToolName;

    public override string Description =>
        "Devolve o saldo atual de cada conta bancária ativa do usuário (corrente, poupança, dinheiro e " +
        "investimento) e o total por moeda. Não inclui cartões de crédito. Use para perguntas como " +
        "\"quanto tenho na conta\" ou \"qual meu saldo total\".";

    protected override string InputSchemaJson => """
        {
          "type": "object",
          "properties": {},
          "additionalProperties": false
        }
        """;

    protected override string DefaultStatusLabel => "Consultando o saldo das suas contas...";

    protected override async Task<AssistantToolResult> ExecuteAsync(
        ToolContext context,
        AccountBalancesToolArguments arguments,
        CancellationToken cancellationToken)
    {
        var accounts = (await _unitOfWork.Accounts.GetByUserIdAsync(context.UserId))
            .Where(account => account.UserId == context.UserId && !account.IsDeleted)
            .OrderByDescending(account => account.Balance)
            .ThenBy(account => account.Name, StringComparer.CurrentCulture)
            .ToList();

        var totals = accounts
            .GroupBy(account => account.Currency)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => new { moeda = group.Key, total = group.Sum(account => account.Balance) })
            .ToList();

        var modelContent = AssistantToolJson.Serialize(new
        {
            quantidadeContas = accounts.Count,
            contas = accounts.Select(account => new
            {
                nome = account.Name,
                tipo = DescribeType(account.Type),
                saldo = account.Balance,
                moeda = account.Currency
            }),
            totalPorMoeda = totals
        });

        var display = new AssistantDisplayBlock
        {
            ToolName = ToolName,
            Title = "Saldo das contas",
            Columns =
            [
                new AssistantDisplayColumn { Key = "account", Label = "Conta" },
                new AssistantDisplayColumn { Key = "type", Label = "Tipo" },
                new AssistantDisplayColumn { Key = "currency", Label = "Moeda" },
                new AssistantDisplayColumn { Key = "balance", Label = "Saldo", Kind = "money" }
            ],
            Rows = accounts
                .Take(AssistantToolLimits.MaxDisplayRows)
                .Select(account => new Dictionary<string, string?>
                {
                    ["account"] = account.Name,
                    ["type"] = DescribeType(account.Type),
                    ["currency"] = account.Currency,
                    ["balance"] = AssistantToolFormat.Money(account.Balance)
                })
                .ToList()
        };

        var summary = $"{accounts.Count} contas; " + string.Join("; ", totals.Select(total =>
            $"{total.moeda} {AssistantToolFormat.Money(total.total)}"));

        // Saldo não vem de lançamentos: não há fonte com filtros da página de transações
        return AssistantToolResult.Success(modelContent, summary.TrimEnd(' ', ';'), display);
    }

    private static string DescribeType(AccountType type) => type switch
    {
        AccountType.Checking => "corrente",
        AccountType.Savings => "poupança",
        AccountType.Cash => "dinheiro",
        AccountType.Investment => "investimento",
        _ => ((int)type).ToString(CultureInfo.InvariantCulture)
    };
}
