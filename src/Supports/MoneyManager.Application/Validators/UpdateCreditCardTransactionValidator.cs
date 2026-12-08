using FluentValidation;
using MoneyManager.Application.DTOs.Request;

namespace MoneyManager.Application.Validators;

public class UpdateCreditCardTransactionValidator : AbstractValidator<UpdateCreditCardTransactionRequestDto>
{
    public UpdateCreditCardTransactionValidator()
    {
        RuleFor(x => x.Description)
            .NotEmpty().WithMessage("Descrição é obrigatória");

        RuleFor(x => x.TotalAmount)
            .GreaterThan(0).WithMessage("Valor deve ser maior que zero");

        // Com a data original no contexto (OriginalDateValidationContext), mantê-la dispensa a janela
        RuleFor(x => x.PurchaseDate)
            .NotEmpty().WithMessage("Data da compra é obrigatória")
            .Must((_, d, context) => OriginalDateValidationContext.IsUnchanged(context, d) || d.Date <= DateTime.UtcNow.Date)
            .WithMessage("A data da compra não pode ser futura")
            .Must((_, d, context) => OriginalDateValidationContext.IsUnchanged(context, d) || d.Date >= DateTime.UtcNow.Date.AddDays(-30))
            .WithMessage("A data da compra não pode ser anterior a 30 dias");
    }
}
