namespace MoneyManager.Application.Services.Assistant;

/// <summary>Argumentos com período (<c>dataInicio</c> e <c>dataFim</c>), validados pela mesma regra.</summary>
public interface IAssistantPeriodArguments
{
    string? StartDate { get; }
    string? EndDate { get; }
}

internal enum AssistantDirection
{
    Expense,
    Income
}

/// <summary>Valores aceitos nos argumentos das ferramentas e sua conversão.</summary>
public static class AssistantToolArgumentValues
{
    public const string SourceAccount = "conta";
    public const string SourceCreditCard = "cartao";
    public const string DirectionExpense = "despesa";
    public const string DirectionIncome = "receita";

    public static readonly IReadOnlyList<string> Sources = [SourceAccount, SourceCreditCard];
    public static readonly IReadOnlyList<string> Directions = [DirectionExpense, DirectionIncome];
    public static readonly IReadOnlyList<string> SortOptions = ["data_desc", "data_asc", "valor_desc", "valor_asc"];

    internal static ReportEntrySource? ParseSource(string? value) => value switch
    {
        SourceAccount => ReportEntrySource.Account,
        SourceCreditCard => ReportEntrySource.CreditCard,
        _ => null
    };

    internal static AssistantDirection? ParseDirection(string? value) => value switch
    {
        DirectionExpense => AssistantDirection.Expense,
        DirectionIncome => AssistantDirection.Income,
        _ => null
    };

    /// <summary>Aba da página de transações correspondente à origem filtrada.</summary>
    internal static string? ToTab(ReportEntrySource? source) => source switch
    {
        ReportEntrySource.Account => "bank",
        ReportEntrySource.CreditCard => "card",
        _ => null
    };
}
