using FluentValidation;
using MoneyManager.Application.DTOs.Request;

namespace MoneyManager.Application.Validators;

public class UserActivityListRequestValidator : AbstractValidator<UserActivityListRequestDto>
{
    public const int MaxPageSize = 100;
    public const int MaxSearchLength = 100;
    public static readonly string[] Ranges = ["all", "last30", "30to45", "45to60", "over60", "noRecord", "finalNoticeSent"];

    public UserActivityListRequestValidator()
    {
        RuleFor(x => x.Range)
            .Must(value => value is null || Ranges.Contains(value))
            .WithMessage("Faixa inválida: use all, last30, 30to45, 45to60, over60, noRecord ou finalNoticeSent.");

        RuleFor(x => x.Search)
            .MaximumLength(MaxSearchLength)
            .WithMessage($"A busca deve ter no máximo {MaxSearchLength} caracteres.");

        RuleFor(x => x.Page)
            .GreaterThanOrEqualTo(1)
            .WithMessage("A página deve ser maior ou igual a 1.");

        RuleFor(x => x.PageSize)
            .InclusiveBetween(1, MaxPageSize)
            .WithMessage($"O tamanho da página deve estar entre 1 e {MaxPageSize}.");
    }
}
