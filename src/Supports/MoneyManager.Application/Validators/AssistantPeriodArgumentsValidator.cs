using FluentValidation;
using MoneyManager.Application.Services.Assistant;

namespace MoneyManager.Application.Validators;

/// <summary>
/// Regra de período das ferramentas do assistente: datas no formato AAAA-MM-DD, fim igual ou
/// posterior ao início e no máximo 24 meses. As mensagens voltam ao modelo para ele corrigir a chamada.
/// </summary>
public class AssistantPeriodArgumentsValidator : AbstractValidator<IAssistantPeriodArguments>
{
    public AssistantPeriodArgumentsValidator()
    {
        RuleFor(x => x.StartDate)
            .NotEmpty().WithMessage("Informe dataInicio no formato AAAA-MM-DD.")
            .Must(BeValidDate).WithMessage("dataInicio inválida: use o formato AAAA-MM-DD.");

        RuleFor(x => x.EndDate)
            .NotEmpty().WithMessage("Informe dataFim no formato AAAA-MM-DD.")
            .Must(BeValidDate).WithMessage("dataFim inválida: use o formato AAAA-MM-DD.");

        RuleFor(x => x)
            .Must(HaveEndOnOrAfterStart).WithMessage("dataFim deve ser igual ou posterior a dataInicio.")
            .Must(FitMaxPeriod).WithMessage($"O período deve ter no máximo {AssistantToolLimits.MaxPeriodMonths} meses. Divida a consulta em períodos menores.")
            .When(x => BeValidDate(x.StartDate) && BeValidDate(x.EndDate));
    }

    private static bool BeValidDate(string? value) => AssistantToolFormat.TryParseDate(value, out _);

    private static bool HaveEndOnOrAfterStart(IAssistantPeriodArguments arguments)
    {
        AssistantToolFormat.TryParseDate(arguments.StartDate, out var start);
        AssistantToolFormat.TryParseDate(arguments.EndDate, out var end);
        return end >= start;
    }

    // De 01/01/2025 a 31/12/2026 são 24 meses; a partir de 01/01/2027 passa do limite
    private static bool FitMaxPeriod(IAssistantPeriodArguments arguments)
    {
        AssistantToolFormat.TryParseDate(arguments.StartDate, out var start);
        AssistantToolFormat.TryParseDate(arguments.EndDate, out var end);
        return end < start.AddMonths(AssistantToolLimits.MaxPeriodMonths);
    }
}
