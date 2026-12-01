using FluentValidation;
using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.Services.Assistant;

namespace MoneyManager.Application.Validators;

/// <summary>Configurações do assistente: modelo da tabela de preços, cota de 1 a 50, teto maior que zero.</summary>
public class AssistantSettingsUpdateValidator : AbstractValidator<AssistantSettingsUpdateRequestDto>
{
    public const int MinDailyQuota = 1;
    public const int MaxDailyQuota = 50;
    public const decimal MaxMonthlyCostCapUsd = 10_000m;

    public AssistantSettingsUpdateValidator(AssistantOptions options)
    {
        RuleFor(x => x.Model)
            .Must(model => !string.IsNullOrWhiteSpace(model) && options.Pricing.ContainsKey(model.Trim()))
            .WithMessage($"Escolha um modelo da tabela de preços: {string.Join(", ", options.Pricing.Keys.Order(StringComparer.Ordinal))}.");

        RuleFor(x => x.DailyQuota)
            .InclusiveBetween(MinDailyQuota, MaxDailyQuota)
            .WithMessage($"A cota diária deve ficar entre {MinDailyQuota} e {MaxDailyQuota} perguntas.");

        RuleFor(x => x.MonthlyCostCapUsd)
            .GreaterThan(0m)
            .WithMessage("O teto de custo mensal deve ser maior que zero.")
            .LessThanOrEqualTo(MaxMonthlyCostCapUsd)
            .WithMessage("O teto de custo mensal deve ser de no máximo US$ 10.000.");

        RuleFor(x => x.ErrorAlertThresholdPercent)
            .InclusiveBetween(1, 100)
            .WithMessage("O limiar de alerta de erro deve ficar entre 1% e 100%.");
    }
}

/// <summary>Nova versão do prompt: conteúdo obrigatório e limitado; anotação opcional.</summary>
public class AssistantPromptCreateValidator : AbstractValidator<AssistantPromptCreateRequestDto>
{
    public const int MaxContentLength = 20_000;
    public const int MaxNotesLength = 500;

    public AssistantPromptCreateValidator()
    {
        RuleFor(x => x.Content)
            .Must(content => !string.IsNullOrWhiteSpace(content))
            .WithMessage("Escreva o conteúdo do prompt.")
            .MaximumLength(MaxContentLength)
            .WithMessage($"O prompt deve ter no máximo {MaxContentLength} caracteres.");

        RuleFor(x => x.Notes)
            .MaximumLength(MaxNotesLength)
            .WithMessage($"A anotação deve ter no máximo {MaxNotesLength} caracteres.");
    }
}
