using FluentValidation;
using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.Services;

namespace MoneyManager.Application.Validators;

public class CreateTransactionValidator : AbstractValidator<CreateTransactionRequestDto>
{
    public CreateTransactionValidator()
    {
        RuleFor(x => x.AccountId)
            .NotEmpty().WithMessage("Account ID is required");

        RuleFor(x => x.Amount)
            .GreaterThan(0).WithMessage("Amount must be greater than 0");

        RuleFor(x => x.Type)
            .IsInEnum().WithMessage("Invalid transaction type");

        // A origem statement_import e seus campos são exclusivos da confirmação de importação de extrato
        RuleFor(x => x.Source)
            .NotEqual(AccountStatementImportService.StatementImportSource)
            .WithMessage("Origem de transação inválida");

        RuleFor(x => x)
            .Must(x => x.StatementImportId is null && x.ImportFingerprint is null)
            .WithName("Source")
            .WithMessage("Campos de importação de extrato não são aceitos neste cadastro");

        // Na edição (OriginalDateValidationContext), a data original mantida dispensa a janela
        RuleFor(x => x.Date)
            .NotEmpty().WithMessage("Date is required")
            .Must((_, d, context) => OriginalDateValidationContext.IsUnchanged(context, d) || d.Date <= DateTime.UtcNow.Date)
            .WithMessage("A data não pode ser futura")
            .Must((_, d, context) => OriginalDateValidationContext.IsUnchanged(context, d) || d.Date >= DateTime.UtcNow.Date.AddDays(-30))
            .WithMessage("A data não pode ser anterior a 30 dias");
    }
}
