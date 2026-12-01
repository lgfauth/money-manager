using FluentValidation;
using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.Services.Assistant;

namespace MoneyManager.Application.Validators;

/// <summary>Página da lista de conversas: página a partir de 1 e de 1 a 50 itens.</summary>
public class AssistantConversationListValidator : AbstractValidator<AssistantConversationListRequestDto>
{
    public const int MaxPageSize = 50;

    public AssistantConversationListValidator()
    {
        RuleFor(x => x.Page)
            .GreaterThanOrEqualTo(1)
            .WithMessage("A página deve ser 1 ou maior.");

        RuleFor(x => x.PageSize)
            .InclusiveBetween(1, MaxPageSize)
            .WithMessage($"O tamanho da página deve ficar entre 1 e {MaxPageSize}.");
    }
}

/// <summary>Título da conversa: de 1 a 60 caracteres, sem contar espaços nas pontas.</summary>
public class AssistantConversationRenameValidator : AbstractValidator<AssistantConversationRenameRequestDto>
{
    public AssistantConversationRenameValidator()
    {
        RuleFor(x => x.Title)
            .Must(title => !string.IsNullOrWhiteSpace(title))
            .WithMessage("Informe o título da conversa.")
            .Must(title => title is null || title.Trim().Length <= AssistantService.MaxTitleLength)
            .WithMessage($"O título deve ter no máximo {AssistantService.MaxTitleLength} caracteres.");
    }
}

/// <summary>
/// Avaliação: <c>up</c> ou <c>down</c>; no 👎, motivo entre os aceitos; comentário até 500
/// caracteres. O motivo do 👍 é ignorado, então não é validado.
/// </summary>
public class AssistantFeedbackValidator : AbstractValidator<AssistantFeedbackRequestDto>
{
    public const int MaxCommentLength = 500;

    public AssistantFeedbackValidator()
    {
        RuleFor(x => x.Rating)
            .Must(rating => AssistantConversationService.TryParseRating(rating, out _))
            .WithMessage("A avaliação deve ser \"up\" ou \"down\".");

        RuleFor(x => x.Reason)
            .Must(reason => AssistantConversationService.FeedbackReasons.Contains(reason!.Trim().ToLowerInvariant()))
            .When(x => !string.IsNullOrWhiteSpace(x.Reason) && IsDown(x.Rating))
            .WithMessage($"O motivo deve ser um destes: {string.Join(", ", AssistantConversationService.FeedbackReasons)}.");

        RuleFor(x => x.Comment)
            .MaximumLength(MaxCommentLength)
            .WithMessage($"O comentário deve ter no máximo {MaxCommentLength} caracteres.");
    }

    private static bool IsDown(string? rating)
        => AssistantConversationService.TryParseRating(rating, out var parsed) && parsed == Domain.Enums.AssistantFeedbackRating.Down;
}
