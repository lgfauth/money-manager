using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Interfaces;

namespace MoneyManager.Application.Services.Assistant.Tools;

/// <summary><c>listar_categorias</c> não tem argumentos.</summary>
public sealed class ListCategoriesToolArguments;

/// <summary><c>listar_categorias</c>: categorias ativas do usuário, de receita e de despesa.</summary>
public class ListCategoriesTool : AssistantTool<ListCategoriesToolArguments>
{
    public const string ToolName = "listar_categorias";

    private readonly IUnitOfWork _unitOfWork;

    public ListCategoriesTool(IUnitOfWork unitOfWork)
        : base(validator: null)
    {
        _unitOfWork = unitOfWork;
    }

    public override string Name => ToolName;

    public override string Description =>
        "Lista as categorias do usuário (nome, id e se é de receita ou de despesa), sem as excluídas. Use " +
        "quando precisar do nome exato de uma categoria para outra ferramenta ou quando o usuário perguntar " +
        "quais categorias ele tem.";

    protected override string InputSchemaJson => """
        {
          "type": "object",
          "properties": {},
          "additionalProperties": false
        }
        """;

    protected override string DefaultStatusLabel => "Consultando suas categorias...";

    protected override async Task<AssistantToolResult> ExecuteAsync(
        ToolContext context,
        ListCategoriesToolArguments arguments,
        CancellationToken cancellationToken)
    {
        var categories = (await _unitOfWork.Categories.GetByUserIdAsync(context.UserId))
            .Where(category => category.UserId == context.UserId && !category.IsDeleted)
            .OrderBy(category => category.Type == CategoryType.Expense ? 0 : 1)
            .ThenBy(category => category.Name, StringComparer.CurrentCulture)
            .ToList();

        var modelContent = AssistantToolJson.Serialize(new
        {
            quantidade = categories.Count,
            categorias = categories.Select(category => new
            {
                id = category.Id,
                nome = category.Name,
                tipo = DescribeType(category.Type)
            })
        });

        var display = new AssistantDisplayBlock
        {
            ToolName = ToolName,
            Title = "Suas categorias",
            Columns =
            [
                new AssistantDisplayColumn { Key = "category", Label = "Categoria" },
                new AssistantDisplayColumn { Key = "type", Label = "Tipo" }
            ],
            Rows = categories
                .Take(AssistantToolLimits.MaxDisplayRows)
                .Select(category => new Dictionary<string, string?>
                {
                    ["category"] = category.Name,
                    ["type"] = DescribeType(category.Type)
                })
                .ToList()
        };

        var expenses = categories.Count(category => category.Type == CategoryType.Expense);
        var summary = $"{categories.Count} categorias ({expenses} de despesa, {categories.Count - expenses} de receita)";
        return AssistantToolResult.Success(modelContent, summary, categories.Count > 0 ? display : null);
    }

    private static string DescribeType(CategoryType type)
        => type == CategoryType.Income ? AssistantToolArgumentValues.DirectionIncome : AssistantToolArgumentValues.DirectionExpense;
}
