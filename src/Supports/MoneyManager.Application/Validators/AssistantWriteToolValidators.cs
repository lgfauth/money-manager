using FluentValidation;
using MoneyManager.Application.Services.Assistant;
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

/// <summary>
/// Argumentos de <c>propor_recategorizacoes</c>: ao menos um grupo, cada um com o id da categoria e
/// ao menos uma transação, ids no formato do MongoDB e no máximo
/// <see cref="AssistantToolLimits.MaxItems"/> transações no total (o teto da
/// resposta, menor, é aplicado pela ferramenta).
/// </summary>
public class ProposeRecategorizationsToolValidator : AbstractValidator<ProposeRecategorizationsToolArguments>
{
    private const string IdPattern = "^[0-9a-fA-F]{24}$";

    public ProposeRecategorizationsToolValidator()
    {
        RuleFor(x => x.Groups)
            .NotEmpty().WithMessage("Informe grupos, cada um com novaCategoriaId e transacaoIds.");

        RuleForEach(x => x.Groups)
            .NotNull().WithMessage("Cada grupo precisa de novaCategoriaId e transacaoIds.");

        RuleForEach(x => x.Groups).ChildRules(group =>
        {
            group.RuleFor(x => x.CategoryId)
                .NotEmpty().WithMessage("Informe novaCategoriaId em cada grupo, o id devolvido por listar_categorias.")
                .Matches(IdPattern).WithMessage("novaCategoriaId inválido: use o id devolvido por listar_categorias.");

            group.RuleFor(x => x.TransactionIds)
                .NotEmpty().WithMessage("Informe ao menos um id em transacaoIds, como devolvido por buscar_transacoes.");

            group.RuleForEach(x => x.TransactionIds)
                .NotEmpty().WithMessage("transacaoIds tem um id vazio: use os ids devolvidos por buscar_transacoes.")
                .Matches(IdPattern).WithMessage("transacaoIds tem um id inválido: use os ids devolvidos por buscar_transacoes.");
        });

        RuleFor(x => x.Groups)
            .Must(groups => groups!.Sum(group => group?.TransactionIds?.Count ?? 0) <= AssistantToolLimits.MaxItems)
            .When(x => x.Groups is { Count: > 0 })
            .WithMessage($"Envie no máximo {AssistantToolLimits.MaxItems} transações por chamada.");
    }
}
