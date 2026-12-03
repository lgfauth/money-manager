using FluentValidation;
using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.Services.Assistant;

namespace MoneyManager.Application.Validators;

/// <summary>
/// Corpo da confirmação de uma proposta do assistente: lista ausente confirma tudo; informada, precisa
/// ter ao menos uma transação, ids no formato do MongoDB e no máximo o tamanho de um lote. Se cada id
/// pertence ao lote é conferido pelo <see cref="AssistantActionService"/>.
/// </summary>
public class ConfirmAssistantActionRequestValidator : AbstractValidator<ConfirmAssistantActionRequestDto>
{
    private const string IdPattern = "^[0-9a-fA-F]{24}$";

    public ConfirmAssistantActionRequestValidator()
    {
        When(x => x.TransactionIds is not null, () =>
        {
            RuleFor(x => x.TransactionIds)
                .NotEmpty().WithMessage("Selecione ao menos uma transação para confirmar.")
                .Must(ids => ids!.Count <= AssistantToolLimits.MaxItems)
                .WithMessage($"Selecione no máximo {AssistantToolLimits.MaxItems} transações.");

            RuleForEach(x => x.TransactionIds)
                .NotEmpty().WithMessage("Transação selecionada inválida.")
                .Matches(IdPattern).WithMessage("Transação selecionada inválida.");
        });
    }
}
