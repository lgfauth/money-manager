using FluentValidation;
using MoneyManager.Application.DTOs.Request;

namespace MoneyManager.Application.Validators;

public class ForgotPasswordRequestValidator : AbstractValidator<ForgotPasswordRequestDto>
{
    /// <summary>Tamanho máximo de um endereço de e-mail (RFC 5321).</summary>
    public const int MaxEmailLength = 254;

    public ForgotPasswordRequestValidator()
    {
        RuleFor(x => x.Email)
            .NotEmpty().WithMessage("E-mail obrigatório")
            .MaximumLength(MaxEmailLength).WithMessage("E-mail inválido")
            .EmailAddress().WithMessage("E-mail inválido");
    }
}

public class ResetPasswordRequestValidator : AbstractValidator<ResetPasswordRequestDto>
{
    public ResetPasswordRequestValidator()
    {
        RuleFor(x => x.Token)
            .NotEmpty().WithMessage("Token obrigatório")
            .MaximumLength(ConfirmEmailRequestValidator.MaxTokenLength).WithMessage("Token inválido");

        RuleFor(x => x.NewPassword)
            .NotEmpty().WithMessage("Nova senha obrigatória")
            .MustBeStrongPassword();
    }
}
