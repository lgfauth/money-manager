using System.Text.RegularExpressions;
using FluentValidation;
using FluentValidation.Results;
using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.Services.Email;

namespace MoneyManager.Application.Validators;

/// <summary>
/// Template de e-mail editado no Backoffice: assunto e corpo obrigatórios e limitados; só os
/// placeholders permitidos para o tipo, no assunto e no corpo; os obrigatórios presentes no corpo;
/// nenhum placeholder incompleto (<c>{{nome</c>).
/// </summary>
public partial class EmailTemplateUpdateValidator : AbstractValidator<EmailTemplateUpdateRequestDto>
{
    public const int MaxSubjectLength = 200;
    public const int MaxMarkdownLength = 20_000;

    // Qualquer coisa entre chaves duplas, para acusar também nomes inválidos como {{nome_completo}}
    [GeneratedRegex(@"\{\{([^{}]*)\}\}")]
    private static partial Regex AnyPlaceholderRegex();

    [GeneratedRegex(@"^[a-zA-Z]+$")]
    private static partial Regex PlaceholderNameRegex();

    public EmailTemplateUpdateValidator()
    {
        RuleFor(x => x.Type)
            .IsInEnum()
            .WithMessage("Tipo de e-mail desconhecido.");

        RuleFor(x => x.Subject)
            .Must(subject => !string.IsNullOrWhiteSpace(subject))
            .WithMessage("Escreva o assunto do e-mail.")
            .MaximumLength(MaxSubjectLength)
            .WithMessage($"O assunto deve ter no máximo {MaxSubjectLength} caracteres.")
            .Must(subject => subject is null || (!subject.Contains('\n') && !subject.Contains('\r')))
            .WithMessage("O assunto deve ficar em uma linha só.");

        RuleFor(x => x.Markdown)
            .Must(markdown => !string.IsNullOrWhiteSpace(markdown))
            .WithMessage("Escreva o conteúdo do e-mail.")
            .MaximumLength(MaxMarkdownLength)
            .WithMessage($"O conteúdo deve ter no máximo {MaxMarkdownLength} caracteres.");

        RuleFor(x => x)
            .Custom(ValidatePlaceholders)
            .When(x => Enum.IsDefined(x.Type));
    }

    private static void ValidatePlaceholders(EmailTemplateUpdateRequestDto request, ValidationContext<EmailTemplateUpdateRequestDto> context)
    {
        var definition = EmailTemplateCatalog.Get(request.Type);
        var allowed = definition.AllowedPlaceholders.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var allowedList = string.Join(", ", definition.AllowedPlaceholders.Select(Format));

        CheckField(nameof(request.Subject), "assunto", request.Subject ?? string.Empty);
        CheckField(nameof(request.Markdown), "conteúdo", request.Markdown ?? string.Empty);

        var bodyPlaceholders = EmailRenderer.FindPlaceholders(request.Markdown ?? string.Empty);
        foreach (var required in definition.RequiredPlaceholders.Where(r => !bodyPlaceholders.Contains(r, StringComparer.OrdinalIgnoreCase)))
        {
            // ValidationFailure direto, sem passar pelo formatador de mensagens (as chaves seriam lidas como variáveis)
            context.AddFailure(new ValidationFailure(
                nameof(request.Markdown),
                $"O conteúdo precisa ter o placeholder {Format(required)}."));
        }

        void CheckField(string propertyName, string fieldLabel, string text)
        {
            var unknown = AnyPlaceholderRegex().Matches(text)
                .Select(m => m.Groups[1].Value.Trim())
                .Where(name => !PlaceholderNameRegex().IsMatch(name) || !allowed.Contains(name))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            foreach (var name in unknown)
            {
                context.AddFailure(new ValidationFailure(
                    propertyName,
                    $"O placeholder {Format(name)} não pode ser usado no {fieldLabel} deste e-mail. Use apenas: {allowedList}."));
            }

            var remaining = AnyPlaceholderRegex().Replace(text, string.Empty);
            if (remaining.Contains("{{") || remaining.Contains("}}"))
            {
                context.AddFailure(new ValidationFailure(
                    propertyName,
                    $"Há um placeholder incompleto no {fieldLabel}: escreva-o como {Format(EmailTemplateCatalog.Name)}, com duas chaves de cada lado."));
            }
        }
    }

    private static string Format(string name) => "{{" + name + "}}";
}

/// <summary>Envio de teste: um endereço de e-mail válido.</summary>
public partial class EmailTemplateSendTestValidator : AbstractValidator<EmailTemplateSendTestRequestDto>
{
    public const int MaxEmailLength = 254;

    [GeneratedRegex(@"^[^\s@,;<>]+@[^\s@,;<>]+\.[^\s@,;<>]+$")]
    private static partial Regex SingleAddressRegex();

    public EmailTemplateSendTestValidator()
    {
        RuleFor(x => x.ToEmail)
            .Must(email => !string.IsNullOrWhiteSpace(email))
            .WithMessage("Informe o e-mail que vai receber o teste.")
            .MaximumLength(MaxEmailLength)
            .WithMessage($"O e-mail deve ter no máximo {MaxEmailLength} caracteres.")
            // Um único endereço: sem espaço, vírgula, ponto e vírgula ou sinais de maior e menor,
            // para não virar lista de destinatários no provedor
            .Must(email => email is null || SingleAddressRegex().IsMatch(email.Trim()))
            .WithMessage("Informe um e-mail válido.");
    }
}
