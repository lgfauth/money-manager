using Microsoft.Extensions.Logging;
using MoneyManager.Application.DTOs.Response;
using MoneyManager.Application.Services.Email;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Interfaces;

namespace MoneyManager.Application.Services;

public interface IEmailTemplateAdminService
{
    /// <summary>Um item por tipo do catálogo: o template gravado ou, se não houver, o padrão.</summary>
    Task<IReadOnlyList<EmailTemplateSummaryResponseDto>> GetAllAsync();

    /// <summary>Template do tipo para edição (gravado ou padrão).</summary>
    Task<EmailTemplateResponseDto> GetAsync(EmailType type);

    /// <summary>
    /// Grava o template já validado por <c>EmailTemplateUpdateValidator</c> e convertido pela API
    /// Backoffice. O próximo e-mail do tipo processado pelo Worker usa o texto novo.
    /// </summary>
    Task<EmailTemplateResponseDto> UpdateAsync(EmailType type, EmailTemplateDraft draft, string operatorUsername);

    /// <summary>Monta o e-mail com os dados de exemplo do tipo, com cabeçalho e rodapé fixos.</summary>
    EmailTemplatePreviewResponseDto Preview(EmailType type, EmailTemplateDraft draft);

    /// <summary>
    /// Grava na fila um e-mail de teste do tipo, com os dados de exemplo e sem usuário, para o
    /// endereço informado. O Worker o envia com o template gravado no momento do envio.
    /// </summary>
    Task<EmailTemplateSendTestResponseDto> SendTestAsync(EmailType type, string toEmail, string operatorUsername);

    /// <summary>
    /// Cria o template padrão de cada tipo que ainda não tiver um; nunca altera um template
    /// existente. Devolve quantos foram criados.
    /// </summary>
    Task<int> EnsureDefaultsAsync();
}

/// <summary>
/// Regras da edição dos templates de e-mail no Backoffice (especificação 013). Fica na Application
/// para ser testada sem a API do Backoffice, que converte o Markdown e registra a auditoria.
/// </summary>
public class EmailTemplateAdminService : IEmailTemplateAdminService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly IEmailOutboxService _outboxService;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<EmailTemplateAdminService> _logger;

    public EmailTemplateAdminService(
        IUnitOfWork unitOfWork,
        IEmailOutboxService outboxService,
        TimeProvider timeProvider,
        ILogger<EmailTemplateAdminService> logger)
    {
        _unitOfWork = unitOfWork;
        _outboxService = outboxService;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<IReadOnlyList<EmailTemplateSummaryResponseDto>> GetAllAsync()
    {
        var stored = (await _unitOfWork.EmailTemplates.GetAllAsync()).ToDictionary(t => t.Type);

        return EmailTemplateCatalog.All
            .Select(definition => Fill(new EmailTemplateSummaryResponseDto(), definition, stored.GetValueOrDefault(definition.Type)))
            .ToList();
    }

    public async Task<EmailTemplateResponseDto> GetAsync(EmailType type)
    {
        var definition = EmailTemplateCatalog.Get(type);
        return MapDetail(definition, await _unitOfWork.EmailTemplates.GetAsync(type));
    }

    public async Task<EmailTemplateResponseDto> UpdateAsync(EmailType type, EmailTemplateDraft draft, string operatorUsername)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var definition = EmailTemplateCatalog.Get(type);

        var template = new EmailTemplate
        {
            Type = type,
            Subject = draft.Subject.Trim(),
            Markdown = draft.Markdown.Trim(),
            Html = draft.Html,
            Text = draft.Text,
            UpdatedAt = _timeProvider.GetUtcNow().UtcDateTime,
            UpdatedBy = NormalizeOperator(operatorUsername),
        };

        await _unitOfWork.EmailTemplates.SaveAsync(template);

        _logger.LogInformation("Template de e-mail {Type} alterado por {Operator}", type, template.UpdatedBy);
        return MapDetail(definition, template);
    }

    public EmailTemplatePreviewResponseDto Preview(EmailType type, EmailTemplateDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var definition = EmailTemplateCatalog.Get(type);

        var rendered = EmailRenderer.Render(draft.Content with { Subject = draft.Subject.Trim() }, definition.SampleValues);
        return new EmailTemplatePreviewResponseDto
        {
            Subject = rendered.Subject,
            Html = rendered.Html,
            Text = rendered.Text,
        };
    }

    public async Task<EmailTemplateSendTestResponseDto> SendTestAsync(EmailType type, string toEmail, string operatorUsername)
    {
        var definition = EmailTemplateCatalog.Get(type);

        // Sem usuário: o teste não pertence a uma conta e não entra nos limites de envio
        var item = await _outboxService.EnqueueAsync(type, userId: null, toEmail, definition.SampleValues);

        _logger.LogInformation(
            "Envio de teste do template {Type} enfileirado por {Operator}: item {OutboxItemId}",
            type, NormalizeOperator(operatorUsername), item.Id);

        return new EmailTemplateSendTestResponseDto { OutboxItemId = item.Id };
    }

    public async Task<int> EnsureDefaultsAsync()
    {
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var created = 0;

        foreach (var definition in EmailTemplateCatalog.All)
        {
            if (await _unitOfWork.EmailTemplates.AddIfMissingAsync(EmailTemplateCatalog.CreateDefaultTemplate(definition.Type, now)))
            {
                created++;
                _logger.LogInformation("Template padrão de e-mail {Type} criado", definition.Type);
            }
        }

        return created;
    }

    private static EmailTemplateResponseDto MapDetail(EmailTypeDefinition definition, EmailTemplate? stored)
    {
        var detail = Fill(new EmailTemplateResponseDto(), definition, stored);
        detail.Markdown = stored?.Markdown ?? definition.DefaultMarkdown;
        return detail;
    }

    private static T Fill<T>(T dto, EmailTypeDefinition definition, EmailTemplate? stored)
        where T : EmailTemplateSummaryResponseDto
    {
        dto.Type = definition.Type;
        dto.DisplayName = definition.DisplayName;
        dto.Subject = stored?.Subject ?? definition.DefaultSubject;
        dto.IsDefault = stored is null || stored.UpdatedBy == EmailTemplate.SystemUser;
        dto.UpdatedBy = stored?.UpdatedBy;
        dto.UpdatedAt = stored?.UpdatedAt;
        dto.AllowedPlaceholders = [.. definition.AllowedPlaceholders];
        dto.RequiredPlaceholders = [.. definition.RequiredPlaceholders];
        return dto;
    }

    private static string NormalizeOperator(string? operatorUsername)
        => string.IsNullOrWhiteSpace(operatorUsername) ? "unknown" : operatorUsername.Trim();
}
