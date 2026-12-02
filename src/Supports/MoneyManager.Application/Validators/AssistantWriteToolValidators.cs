using FluentValidation;
using MoneyManager.Application.Services.Assistant.Tools;

namespace MoneyManager.Application.Validators;

/// <summary>Argumentos de <c>propor_recategorizacao</c>: ids no formato do MongoDB.</summary>
public class ProposeRecategorizationToolValidator : AbstractValidator<ProposeRecategorizationToolArguments>
{
    private const string IdPattern = "^[0-9a-fA-F]{24}$";

    public ProposeRecategorizationToolValidator()
    {
        RuleFor(x => x.TransactionId)
            .NotEmpty().WithMessage("Informe transacaoId, o id devolvido por buscar_transacoes.")
            .Matches(IdPattern).WithMessage("transacaoId inválido: use o id devolvido por buscar_transacoes.");

        RuleFor(x => x.CategoryId)
            .NotEmpty().WithMessage("Informe novaCategoriaId, o id devolvido por listar_categorias.")
            .Matches(IdPattern).WithMessage("novaCategoriaId inválido: use o id devolvido por listar_categorias.");
    }
}
