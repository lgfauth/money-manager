using FluentValidation;
using MoneyManager.Application.DTOs.Request;

namespace MoneyManager.Application.Validators;

/// <summary>
/// Pedido de exclusão de conta inativa: e-mail digitado obrigatório e motivo com 10 a 500 caracteres
/// (sem contar os espaços nas pontas). A comparação do e-mail com o do usuário fica no service.
/// </summary>
public class InactiveAccountDeletionRequestValidator : AbstractValidator<InactiveAccountDeletionRequestDto>
{
    public const int MinReasonLength = 10;
    public const int MaxReasonLength = 500;
    public const int MaxEmailLength = 256;

    public InactiveAccountDeletionRequestValidator()
    {
        RuleFor(x => x.ConfirmEmail)
            .Must(value => !string.IsNullOrWhiteSpace(value))
            .WithMessage("Digite o e-mail do usuário para confirmar a exclusão.")
            .MaximumLength(MaxEmailLength)
            .WithMessage($"O e-mail deve ter no máximo {MaxEmailLength} caracteres.");

        RuleFor(x => x.Reason)
            .Must(value => (value?.Trim().Length ?? 0) >= MinReasonLength)
            .WithMessage($"O motivo deve ter pelo menos {MinReasonLength} caracteres.")
            .Must(value => (value?.Trim().Length ?? 0) <= MaxReasonLength)
            .WithMessage($"O motivo deve ter no máximo {MaxReasonLength} caracteres.");
    }
}
