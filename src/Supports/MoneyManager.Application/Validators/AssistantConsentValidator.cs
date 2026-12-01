using FluentValidation;
using MoneyManager.Application.DTOs.Request;

namespace MoneyManager.Application.Validators;

/// <summary>Aceite do consentimento: a versão do texto lido é obrigatória.</summary>
public class AssistantConsentValidator : AbstractValidator<AssistantConsentRequestDto>
{
    public const int MaxVersionLength = 50;

    public AssistantConsentValidator()
    {
        RuleFor(x => x.Version)
            .Must(version => !string.IsNullOrWhiteSpace(version))
            .WithMessage("Informe a versão do termo aceito.")
            .MaximumLength(MaxVersionLength)
            .WithMessage($"A versão do termo deve ter no máximo {MaxVersionLength} caracteres.");
    }
}
