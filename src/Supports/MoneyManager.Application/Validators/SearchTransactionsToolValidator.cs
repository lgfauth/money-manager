using FluentValidation;
using MoneyManager.Application.Services.Assistant;
using MoneyManager.Application.Services.Assistant.Tools;

namespace MoneyManager.Application.Validators;

/// <summary>Argumentos de <c>buscar_transacoes</c>.</summary>
public class SearchTransactionsToolValidator : AbstractValidator<SearchTransactionsToolArguments>
{
    public SearchTransactionsToolValidator()
    {
        Include(new AssistantPeriodArgumentsValidator());

        RuleFor(x => x.Limit)
            .InclusiveBetween(1, AssistantToolLimits.MaxItems)
            .When(x => x.Limit.HasValue)
            .WithMessage($"limite deve ficar entre 1 e {AssistantToolLimits.MaxItems}.");

        RuleFor(x => x.Source)
            .Must(value => AssistantToolArgumentValues.Sources.Contains(value))
            .When(x => x.Source is not null)
            .WithMessage("tipo deve ser \"conta\" ou \"cartao\".");

        RuleFor(x => x.Direction)
            .Must(value => AssistantToolArgumentValues.Directions.Contains(value))
            .When(x => x.Direction is not null)
            .WithMessage("movimento deve ser \"despesa\" ou \"receita\".");

        RuleFor(x => x.SortBy)
            .Must(value => AssistantToolArgumentValues.SortOptions.Contains(value))
            .When(x => x.SortBy is not null)
            .WithMessage("ordenarPor deve ser data_desc, data_asc, valor_desc ou valor_asc.");

        RuleFor(x => x.Category)
            .MaximumLength(100).WithMessage("categoria deve ter no máximo 100 caracteres.");

        RuleFor(x => x.Text)
            .MaximumLength(100).WithMessage("texto deve ter no máximo 100 caracteres.");
    }
}
