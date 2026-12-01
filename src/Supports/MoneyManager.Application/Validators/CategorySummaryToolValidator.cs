using FluentValidation;
using MoneyManager.Application.Services.Assistant;
using MoneyManager.Application.Services.Assistant.Tools;

namespace MoneyManager.Application.Validators;

/// <summary>Argumentos de <c>resumo_por_categoria</c>.</summary>
public class CategorySummaryToolValidator : AbstractValidator<CategorySummaryToolArguments>
{
    public CategorySummaryToolValidator()
    {
        Include(new AssistantPeriodArgumentsValidator());

        RuleFor(x => x.Top)
            .InclusiveBetween(1, CategorySummaryTool.MaxTop)
            .When(x => x.Top.HasValue)
            .WithMessage($"top deve ficar entre 1 e {CategorySummaryTool.MaxTop}.");

        RuleFor(x => x.Source)
            .Must(value => AssistantToolArgumentValues.Sources.Contains(value))
            .When(x => x.Source is not null)
            .WithMessage("tipo deve ser \"conta\" ou \"cartao\".");

        RuleFor(x => x.Direction)
            .Must(value => AssistantToolArgumentValues.Directions.Contains(value))
            .When(x => x.Direction is not null)
            .WithMessage("movimento deve ser \"despesa\" ou \"receita\".");
    }
}
