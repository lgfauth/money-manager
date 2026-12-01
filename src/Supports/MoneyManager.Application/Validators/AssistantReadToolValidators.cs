using FluentValidation;
using MoneyManager.Application.Services.Assistant;
using MoneyManager.Application.Services.Assistant.Tools;

namespace MoneyManager.Application.Validators;

/// <summary>Argumentos de <c>comparar_periodos</c>: dois períodos válidos, cada um com a regra comum.</summary>
public class ComparePeriodsToolValidator : AbstractValidator<ComparePeriodsToolArguments>
{
    private static readonly AssistantPeriodArgumentsValidator PeriodValidator = new();

    public ComparePeriodsToolValidator()
    {
        RuleFor(x => x.PeriodA)
            .NotNull().WithMessage("Informe periodoA com dataInicio e dataFim.")
            .Custom((period, context) => AddPeriodErrors("periodoA", period, context));

        RuleFor(x => x.PeriodB)
            .NotNull().WithMessage("Informe periodoB com dataInicio e dataFim.")
            .Custom((period, context) => AddPeriodErrors("periodoB", period, context));

        RuleFor(x => x.Category)
            .MaximumLength(100)
            .WithMessage("categoria deve ter no máximo 100 caracteres.");

        RuleFor(x => x.Source)
            .Must(value => AssistantToolArgumentValues.Sources.Contains(value))
            .When(x => x.Source is not null)
            .WithMessage("tipo deve ser \"conta\" ou \"cartao\".");

        RuleFor(x => x.Direction)
            .Must(value => AssistantToolArgumentValues.Directions.Contains(value))
            .When(x => x.Direction is not null)
            .WithMessage("movimento deve ser \"despesa\" ou \"receita\".");
    }

    private static void AddPeriodErrors(string name, AssistantPeriodArgument? period, ValidationContext<ComparePeriodsToolArguments> context)
    {
        if (period is null)
            return;

        foreach (var error in PeriodValidator.Validate(period).Errors)
            context.AddFailure(name, $"{name}: {error.ErrorMessage}");
    }
}

/// <summary>Argumentos de <c>fatura_cartao</c>: mês no formato AAAA-MM e nome de cartão curto.</summary>
public class CardInvoiceToolValidator : AbstractValidator<CardInvoiceToolArguments>
{
    public CardInvoiceToolValidator()
    {
        RuleFor(x => x.ReferenceMonth)
            .Matches(@"^\d{4}-(0[1-9]|1[0-2])$")
            .When(x => !string.IsNullOrWhiteSpace(x.ReferenceMonth))
            .WithMessage("mesReferencia inválido: use o formato AAAA-MM (ex.: 2026-10).");

        RuleFor(x => x.Card)
            .MaximumLength(CardInvoiceTool.MaxCardNameLength)
            .WithMessage($"cartao deve ter no máximo {CardInvoiceTool.MaxCardNameLength} caracteres.");
    }
}

/// <summary>Argumentos de <c>detectar_recorrencias</c>: <c>meses</c> de 2 a 12.</summary>
public class DetectRecurrencesToolValidator : AbstractValidator<DetectRecurrencesToolArguments>
{
    public DetectRecurrencesToolValidator()
    {
        RuleFor(x => x.Months)
            .InclusiveBetween(DetectRecurrencesTool.MinMonths, DetectRecurrencesTool.MaxMonths)
            .When(x => x.Months.HasValue)
            .WithMessage($"meses deve ficar entre {DetectRecurrencesTool.MinMonths} e {DetectRecurrencesTool.MaxMonths}.");
    }
}
