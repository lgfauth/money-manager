using FluentValidation;
using MoneyManager.Application.DTOs.Request;

namespace MoneyManager.Application.Validators;

/// <summary>
/// Formato da confirmação de importação de extrato. As regras de negócio dos itens (data, 93 dias, valor,
/// descrição, categoria e comparação com a conta) são revalidadas pelo service contra o cadastro atual.
/// </summary>
public class ConfirmStatementImportValidator : AbstractValidator<ConfirmStatementImportRequestDto>
{
    public const int MaxItems = 5_000;
    public const int MaxDescriptionLength = 500;

    private static readonly HashSet<string> AllowedTypes = new(StringComparer.Ordinal) { "Income", "Expense" };

    public ConfirmStatementImportValidator()
    {
        RuleFor(x => x.Items)
            .Must(i => i is { Count: > 0 }).WithMessage("Selecione ao menos um lançamento para importar.")
            .Must(i => i is null || i.Count <= MaxItems)
            .WithMessage($"Envie no máximo {MaxItems} lançamentos por confirmação.")
            .Must(i => i is null || i.Select(item => item.Id).Distinct(StringComparer.Ordinal).Count() == i.Count)
            .WithMessage("O mesmo lançamento foi enviado mais de uma vez.");

        RuleForEach(x => x.Items).ChildRules(item =>
        {
            item.RuleFor(i => i.Id)
                .NotEmpty().WithMessage("Lançamento sem identificador.");

            item.RuleFor(i => i.Description)
                .MaximumLength(MaxDescriptionLength)
                .WithMessage($"A descrição pode ter no máximo {MaxDescriptionLength} caracteres.");

            item.RuleFor(i => i.Type)
                .Must(t => t is not null && AllowedTypes.Contains(t))
                .WithMessage("Escolha se o lançamento é receita ou despesa.");
        });
    }
}
