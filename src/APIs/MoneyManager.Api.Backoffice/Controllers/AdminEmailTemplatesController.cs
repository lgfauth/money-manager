using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MoneyManager.Api.Administration.Models;
using MoneyManager.Api.Administration.Services;
using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.DTOs.Response;
using MoneyManager.Application.Services;
using MoneyManager.Application.Services.Email;
using MoneyManager.Domain.Enums;

namespace MoneyManager.Api.Administration.Controllers;

/// <summary>
/// Templates dos e-mails do sistema (especificação 013). Lista, detalhe e pré-visualização para
/// qualquer papel; edição e envio de teste só para Admin, com registro de auditoria sem o conteúdo
/// do template e com o endereço de teste mascarado. O tipo na rota é o nome do
/// <see cref="EmailType"/> (ex.: <c>EmailConfirmation</c>).
/// </summary>
[ApiController]
[Route("api/admin/email-templates")]
[Authorize(Policy = AdminPolicies.Viewer)]
public sealed class AdminEmailTemplatesController : ControllerBase
{
    public const string AuditTarget = "email-templates";
    public const string UpdateAction = "email-templates/update";
    public const string SendTestAction = "email-templates/send-test";

    private readonly IEmailTemplateAdminService _templateService;
    private readonly IValidator<EmailTemplateUpdateRequestDto> _updateValidator;
    private readonly IValidator<EmailTemplateSendTestRequestDto> _sendTestValidator;
    private readonly AdminAuditService _auditService;
    private readonly ILogger<AdminEmailTemplatesController> _logger;

    public AdminEmailTemplatesController(
        IEmailTemplateAdminService templateService,
        IValidator<EmailTemplateUpdateRequestDto> updateValidator,
        IValidator<EmailTemplateSendTestRequestDto> sendTestValidator,
        AdminAuditService auditService,
        ILogger<AdminEmailTemplatesController> logger)
    {
        _templateService = templateService;
        _updateValidator = updateValidator;
        _sendTestValidator = sendTestValidator;
        _auditService = auditService;
        _logger = logger;
    }

    private string OperatorUsername => User.Identity?.Name ?? "unknown";

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<EmailTemplateSummaryResponseDto>>> GetAll()
        => Ok(await _templateService.GetAllAsync());

    [HttpGet("{type}")]
    public async Task<ActionResult<EmailTemplateResponseDto>> Get(string type)
    {
        if (!EmailTemplateCatalog.TryParseType(type, out var emailType))
            return TemplateNotFound(type);

        return Ok(await _templateService.GetAsync(emailType));
    }

    /// <summary>Monta o e-mail com o assunto e o corpo enviados (sem gravar) e os dados de exemplo.</summary>
    [HttpPost("{type}/preview")]
    public async Task<ActionResult<EmailTemplatePreviewResponseDto>> Preview(string type, [FromBody] EmailTemplateUpdateRequestDto? request)
    {
        if (!EmailTemplateCatalog.TryParseType(type, out var emailType))
            return TemplateNotFound(type);

        request ??= new EmailTemplateUpdateRequestDto();
        request.Type = emailType;
        var validation = await _updateValidator.ValidateAsync(request);
        if (!validation.IsValid)
            return BadRequest(new { message = "Template inválido", errors = validation.Errors.Select(e => e.ErrorMessage) });

        var draft = EmailTemplateMarkdownConverter.Convert(request.Subject, request.Markdown);
        return Ok(_templateService.Preview(emailType, draft));
    }

    [HttpPut("{type}")]
    [Authorize(Policy = AdminPolicies.Admin)]
    public async Task<ActionResult<EmailTemplateResponseDto>> Update(string type, [FromBody] EmailTemplateUpdateRequestDto? request)
    {
        if (!EmailTemplateCatalog.TryParseType(type, out var emailType))
            return TemplateNotFound(type);

        request ??= new EmailTemplateUpdateRequestDto();
        request.Type = emailType;
        var validation = await _updateValidator.ValidateAsync(request);
        if (!validation.IsValid)
            return BadRequest(new { message = "Template inválido", errors = validation.Errors.Select(e => e.ErrorMessage) });

        // Auditoria sem o conteúdo: só o tipo e os tamanhos
        var parameters = new
        {
            type = emailType.ToString(),
            subjectLength = request.Subject.Trim().Length,
            markdownLength = request.Markdown.Trim().Length,
        };

        try
        {
            var draft = EmailTemplateMarkdownConverter.Convert(request.Subject, request.Markdown);
            var template = await _templateService.UpdateAsync(emailType, draft, OperatorUsername);
            await _auditService.RecordAsync(
                action: UpdateAction,
                operatorUsername: OperatorUsername,
                targetUserId: AuditTarget,
                parameters: parameters,
                isSuccess: true,
                result: new { type = template.Type.ToString(), template.UpdatedAt });

            return Ok(template);
        }
        catch (Exception ex)
        {
            return await FailAsync(ex, UpdateAction, parameters, "Erro ao salvar o template de e-mail");
        }
    }

    /// <summary>Grava na fila um e-mail de teste com o template salvo e os dados de exemplo.</summary>
    [HttpPost("{type}/send-test")]
    [Authorize(Policy = AdminPolicies.Admin)]
    public async Task<ActionResult<EmailTemplateSendTestResponseDto>> SendTest(string type, [FromBody] EmailTemplateSendTestRequestDto? request)
    {
        if (!EmailTemplateCatalog.TryParseType(type, out var emailType))
            return TemplateNotFound(type);

        request ??= new EmailTemplateSendTestRequestDto();
        var validation = await _sendTestValidator.ValidateAsync(request);
        if (!validation.IsValid)
            return BadRequest(new { message = "Envio de teste inválido", errors = validation.Errors.Select(e => e.ErrorMessage) });

        // Auditoria com o endereço mascarado
        var parameters = new { type = emailType.ToString(), toEmail = EmailAddressMask.Mask(request.ToEmail) };

        try
        {
            var result = await _templateService.SendTestAsync(emailType, request.ToEmail, OperatorUsername);
            await _auditService.RecordAsync(
                action: SendTestAction,
                operatorUsername: OperatorUsername,
                targetUserId: AuditTarget,
                parameters: parameters,
                isSuccess: true,
                result: new { result.OutboxItemId });

            return Ok(result);
        }
        catch (Exception ex)
        {
            return await FailAsync(ex, SendTestAction, parameters, "Erro ao enfileirar o e-mail de teste");
        }
    }

    private NotFoundObjectResult TemplateNotFound(string type)
        => NotFound(new { message = $"Template de e-mail '{type}' não encontrado" });

    private async Task<ObjectResult> FailAsync(Exception ex, string action, object parameters, string message)
    {
        // A exceção pode citar o endereço de teste: o log e a auditoria levam só o tipo dela
        _logger.LogError("Falha na ação {Action} dos templates de e-mail no Backoffice: {ExceptionType}", action, ex.GetType().Name);
        await _auditService.RecordAsync(
            action, OperatorUsername, AuditTarget, parameters, isSuccess: false, result: null, errorMessage: ex.GetType().Name);
        return StatusCode(StatusCodes.Status500InternalServerError, new { message });
    }
}
