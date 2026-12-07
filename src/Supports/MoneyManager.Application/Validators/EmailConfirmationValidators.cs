using FluentValidation;
using MoneyManager.Application.DTOs.Request;

namespace MoneyManager.Application.Validators;

public class ConfirmEmailRequestValidator : AbstractValidator<ConfirmEmailRequestDto>
{
    /// <summary>Bem acima dos 43 caracteres do token gerado; só barra entradas absurdas.</summary>
    public const int MaxTokenLength = 256;

    public ConfirmEmailRequestValidator()
    {
        RuleFor(x => x.Token)
            .NotEmpty().WithMessage("Token obrigatório")
            .MaximumLength(MaxTokenLength).WithMessage("Token inválido");
    }
}
