using FluentValidation;
using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.Services.Assistant;

namespace MoneyManager.Application.Validators;

/// <summary>Pergunta ao assistente: obrigatória e com o tamanho máximo de <c>Assistant:MaxQuestionLength</c>.</summary>
public class AssistantAskValidator : AbstractValidator<AssistantAskRequestDto>
{
    public AssistantAskValidator(AssistantOptions options)
    {
        RuleFor(x => x.Question)
            .Must(question => !string.IsNullOrWhiteSpace(question))
            .WithMessage("Escreva uma pergunta.")
            .Must(question => question is null || question.Trim().Length <= options.MaxQuestionLength)
            .WithMessage($"A pergunta deve ter no máximo {options.MaxQuestionLength} caracteres.");
    }
}
