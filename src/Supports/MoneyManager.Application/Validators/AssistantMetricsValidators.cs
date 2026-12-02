using FluentValidation;
using MoneyManager.Application.DTOs.Request;

namespace MoneyManager.Application.Validators;

/// <summary>Período das métricas: as duas datas ou nenhuma, início até o fim, no máximo 366 dias.</summary>
public class AssistantMetricsRequestValidator : AbstractValidator<AssistantMetricsRequestDto>
{
    public const int MaxDays = 366;
    public static readonly string[] Granularities = ["day", "week"];

    public AssistantMetricsRequestValidator()
    {
        RuleFor(x => x)
            .Must(x => x.From.HasValue == x.To.HasValue)
            .WithMessage("Informe a data inicial e a final, ou nenhuma das duas.");

        RuleFor(x => x)
            .Must(x => x.From!.Value <= x.To!.Value)
            .When(x => x.From.HasValue && x.To.HasValue)
            .WithMessage("A data inicial deve ser anterior ou igual à final.");

        RuleFor(x => x)
            .Must(x => x.To!.Value.DayNumber - x.From!.Value.DayNumber + 1 <= MaxDays)
            .When(x => x.From.HasValue && x.To.HasValue && x.From.Value <= x.To.Value)
            .WithMessage($"O período pode ter no máximo {MaxDays} dias.");

        RuleFor(x => x.Granularity)
            .Must(value => value is null || Granularities.Contains(value))
            .WithMessage("Agrupamento inválido: use day ou week.");
    }
}

/// <summary>Filtros do explorador: valores conhecidos, período coerente e página de 1 a 100 itens.</summary>
public class AssistantAdminMessageListValidator : AbstractValidator<AssistantAdminMessageListRequestDto>
{
    public const int MaxPageSize = 100;
    public const int MaxToolLength = 60;
    public static readonly string[] Ratings = ["up", "down", "none"];
    public static readonly string[] Statuses = ["Ok", "Refused", "Error", "Timeout"];

    public AssistantAdminMessageListValidator()
    {
        RuleFor(x => x.Rating)
            .Must(value => value is null || Ratings.Contains(value))
            .WithMessage("Avaliação inválida: use up, down ou none.");

        RuleFor(x => x.Status)
            .Must(value => value is null || Statuses.Contains(value))
            .WithMessage("Status inválido: use Ok, Refused, Error ou Timeout.");

        RuleFor(x => x.Tool)
            .MaximumLength(MaxToolLength)
            .WithMessage($"O nome da ferramenta deve ter no máximo {MaxToolLength} caracteres.");

        RuleFor(x => x.UserId)
            .Must(value => value is null || MongoDB.Bson.ObjectId.TryParse(value, out _))
            .WithMessage("Id de usuário inválido.");

        RuleFor(x => x)
            .Must(x => x.From!.Value <= x.To!.Value)
            .When(x => x.From.HasValue && x.To.HasValue)
            .WithMessage("A data inicial deve ser anterior ou igual à final.");

        RuleFor(x => x.Page)
            .GreaterThanOrEqualTo(1)
            .WithMessage("A página deve ser 1 ou maior.");

        RuleFor(x => x.PageSize)
            .InclusiveBetween(1, MaxPageSize)
            .WithMessage($"O tamanho da página deve ficar entre 1 e {MaxPageSize}.");
    }
}
