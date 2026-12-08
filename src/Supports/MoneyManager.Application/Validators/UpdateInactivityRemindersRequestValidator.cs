using FluentValidation;
using MoneyManager.Application.DTOs.Request;

namespace MoneyManager.Application.Validators;

/// <summary>Preferência de lembretes: o valor (ativar ou desativar) é obrigatório.</summary>
public class UpdateInactivityRemindersRequestValidator : AbstractValidator<UpdateInactivityRemindersRequestDto>
{
    public UpdateInactivityRemindersRequestValidator()
    {
        RuleFor(x => x.Enabled)
            .NotNull()
            .WithMessage("Informe se os lembretes devem ficar ativos.");
    }
}
