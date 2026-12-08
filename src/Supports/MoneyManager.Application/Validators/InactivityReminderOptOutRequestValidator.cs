using FluentValidation;
using MoneyManager.Application.DTOs.Request;

namespace MoneyManager.Application.Validators;

/// <summary>Token do link de desativação: obrigatório e com tamanho razoável.</summary>
public class InactivityReminderOptOutRequestValidator : AbstractValidator<InactivityReminderOptOutRequestDto>
{
    public InactivityReminderOptOutRequestValidator()
    {
        RuleFor(x => x.Token)
            .NotEmpty().WithMessage("Token obrigatório")
            .MaximumLength(ConfirmEmailRequestValidator.MaxTokenLength).WithMessage("Token inválido");
    }
}
