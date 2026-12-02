using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MoneyManager.Api.Administration.Models;
using MoneyManager.Api.Administration.Services;
using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.DTOs.Response;
using MoneyManager.Application.Services.Assistant;

namespace MoneyManager.Api.Administration.Controllers;

/// <summary>
/// Dashboard, configurações e versões do system prompt do assistente financeiro (especificação 009).
/// Leitura para qualquer papel; alteração só para Admin, sempre com registro de auditoria (valor
/// anterior e novo; do prompt, só a versão, nunca o conteúdo).
/// </summary>
[ApiController]
[Route("api/admin/assistant")]
[Authorize(Policy = AdminPolicies.Viewer)]
public sealed class AdminAssistantController : ControllerBase
{
    public const string AuditTarget = "assistant";
    public const string SettingsUpdateAction = "assistant/settings/update";
    public const string PromptCreateAction = "assistant/prompts/create";
    public const string PromptActivateAction = "assistant/prompts/activate";
    public const string MessageViewAction = "assistant/messages/view";

    private readonly IAssistantAdminService _adminService;
    private readonly IAssistantMetricsService _metricsService;
    private readonly IAssistantMessageExplorerService _explorerService;
    private readonly IValidator<AssistantSettingsUpdateRequestDto> _settingsValidator;
    private readonly IValidator<AssistantPromptCreateRequestDto> _promptValidator;
    private readonly IValidator<AssistantMetricsRequestDto> _metricsValidator;
    private readonly IValidator<AssistantAdminMessageListRequestDto> _messageListValidator;
    private readonly AdminAuditService _auditService;
    private readonly ILogger<AdminAssistantController> _logger;

    public AdminAssistantController(
        IAssistantAdminService adminService,
        IAssistantMetricsService metricsService,
        IAssistantMessageExplorerService explorerService,
        IValidator<AssistantSettingsUpdateRequestDto> settingsValidator,
        IValidator<AssistantPromptCreateRequestDto> promptValidator,
        IValidator<AssistantMetricsRequestDto> metricsValidator,
        IValidator<AssistantAdminMessageListRequestDto> messageListValidator,
        AdminAuditService auditService,
        ILogger<AdminAssistantController> logger)
    {
        _adminService = adminService;
        _metricsService = metricsService;
        _explorerService = explorerService;
        _settingsValidator = settingsValidator;
        _promptValidator = promptValidator;
        _metricsValidator = metricsValidator;
        _messageListValidator = messageListValidator;
        _auditService = auditService;
        _logger = logger;
    }

    private string OperatorUsername => User.Identity?.Name ?? "unknown";

    /// <summary>
    /// KPIs, séries e alertas do assistente (<c>from</c> e <c>to</c> em datas de Brasília, com os dois
    /// dias incluídos; <c>granularity</c> day ou week). Sem datas, os últimos 30 dias.
    /// </summary>
    [HttpGet("metrics")]
    public async Task<ActionResult<AssistantMetricsResponseDto>> GetMetrics([FromQuery] AssistantMetricsRequestDto request)
    {
        var validation = await _metricsValidator.ValidateAsync(request);
        if (!validation.IsValid)
            return BadRequest(new { message = "Período inválido", errors = validation.Errors.Select(e => e.ErrorMessage) });

        return Ok(await _metricsService.GetMetricsAsync(request));
    }

    /// <summary>Chamadas, taxa de erro, duração média e satisfação por ferramenta no período.</summary>
    [HttpGet("tools/metrics")]
    public async Task<ActionResult<AssistantToolMetricsResponseDto>> GetToolMetrics([FromQuery] AssistantMetricsRequestDto request)
    {
        var validation = await _metricsValidator.ValidateAsync(request);
        if (!validation.IsValid)
            return BadRequest(new { message = "Período inválido", errors = validation.Errors.Select(e => e.ErrorMessage) });

        return Ok(await _metricsService.GetToolMetricsAsync(request));
    }

    /// <summary>
    /// Explorador: respostas do assistente filtradas por avaliação, status, ferramenta, usuário e
    /// período, paginadas e sem conteúdo (qualquer papel).
    /// </summary>
    [HttpGet("messages")]
    public async Task<ActionResult<PagedResultDto<AssistantAdminMessageItemDto>>> GetMessages([FromQuery] AssistantAdminMessageListRequestDto request)
    {
        var validation = await _messageListValidator.ValidateAsync(request);
        if (!validation.IsValid)
            return BadRequest(new { message = "Filtros inválidos", errors = validation.Errors.Select(e => e.ErrorMessage) });

        return Ok(await _explorerService.GetMessagesAsync(request));
    }

    /// <summary>
    /// Detalhe com o conteúdo da conversa (Operator ou Admin). Toda abertura grava auditoria com o
    /// operador, o usuário dono da mensagem e o id da mensagem; o conteúdo não vai para a auditoria.
    /// </summary>
    [HttpGet("messages/{id}")]
    [Authorize(Policy = AdminPolicies.Operator)]
    public async Task<ActionResult<AssistantAdminMessageDetailDto>> GetMessage(string id)
    {
        var parameters = new { messageId = id };

        try
        {
            var detail = await _explorerService.GetMessageDetailAsync(id);
            await _auditService.RecordAsync(
                action: MessageViewAction,
                operatorUsername: OperatorUsername,
                targetUserId: detail.UserId,
                parameters: parameters,
                isSuccess: true,
                result: new { detail.ConversationId, detail.Status, toolCalls = detail.ToolCalls.Count });

            return Ok(detail);
        }
        catch (KeyNotFoundException ex)
        {
            await _auditService.RecordAsync(
                MessageViewAction, OperatorUsername, AuditTarget, parameters, isSuccess: false, result: null, errorMessage: ex.Message);
            return NotFound(new { message = ex.Message });
        }
        catch (Exception ex)
        {
            return await FailAsync(ex, MessageViewAction, parameters, "Erro ao abrir a mensagem do assistente");
        }
    }

    [HttpGet("settings")]
    public async Task<ActionResult<AssistantSettingsResponseDto>> GetSettings()
        => Ok(await _adminService.GetSettingsAsync());

    [HttpPut("settings")]
    [Authorize(Policy = AdminPolicies.Admin)]
    public async Task<ActionResult<AssistantSettingsResponseDto>> UpdateSettings([FromBody] AssistantSettingsUpdateRequestDto? request)
    {
        request ??= new AssistantSettingsUpdateRequestDto();
        var validation = await _settingsValidator.ValidateAsync(request);
        if (!validation.IsValid)
            return BadRequest(new { message = "Configurações inválidas", errors = validation.Errors.Select(e => e.ErrorMessage) });

        try
        {
            var change = await _adminService.UpdateSettingsAsync(request, OperatorUsername);
            await _auditService.RecordAsync(
                action: SettingsUpdateAction,
                operatorUsername: OperatorUsername,
                targetUserId: AuditTarget,
                parameters: new { previous = SettingsSnapshot(change.Previous), current = SettingsSnapshot(change.Current) },
                isSuccess: true,
                result: SettingsSnapshot(change.Current));

            return Ok(change.Current);
        }
        catch (Exception ex)
        {
            return await FailAsync(ex, SettingsUpdateAction, SettingsSnapshot(request), "Erro ao salvar as configurações do assistente");
        }
    }

    [HttpGet("prompts")]
    public async Task<ActionResult<IReadOnlyList<AssistantPromptResponseDto>>> GetPrompts()
        => Ok(await _adminService.GetPromptsAsync());

    [HttpPost("prompts")]
    [Authorize(Policy = AdminPolicies.Admin)]
    public async Task<ActionResult<AssistantPromptResponseDto>> CreatePrompt([FromBody] AssistantPromptCreateRequestDto? request)
    {
        request ??= new AssistantPromptCreateRequestDto();
        var validation = await _promptValidator.ValidateAsync(request);
        if (!validation.IsValid)
            return BadRequest(new { message = "Prompt inválido", errors = validation.Errors.Select(e => e.ErrorMessage) });

        // Auditoria sem o conteúdo do prompt: só o tamanho e a versão criada
        var parameters = new { contentLength = request.Content.Trim().Length, hasNotes = !string.IsNullOrWhiteSpace(request.Notes) };

        try
        {
            var prompt = await _adminService.CreatePromptAsync(request, OperatorUsername);
            await _auditService.RecordAsync(
                action: PromptCreateAction,
                operatorUsername: OperatorUsername,
                targetUserId: AuditTarget,
                parameters: parameters,
                isSuccess: true,
                result: new { version = prompt.Version, isActive = prompt.IsActive });

            return Ok(prompt);
        }
        catch (Exception ex)
        {
            return await FailAsync(ex, PromptCreateAction, parameters, "Erro ao criar a versão do prompt");
        }
    }

    [HttpPost("prompts/{version:int}/activate")]
    [Authorize(Policy = AdminPolicies.Admin)]
    public async Task<IActionResult> ActivatePrompt(int version)
    {
        var parameters = new { version };

        try
        {
            var change = await _adminService.ActivatePromptAsync(version, OperatorUsername);
            await _auditService.RecordAsync(
                action: PromptActivateAction,
                operatorUsername: OperatorUsername,
                targetUserId: AuditTarget,
                parameters: parameters,
                isSuccess: true,
                result: new { previousVersion = change.Previous, activeVersion = change.Current });

            return Ok(new { previousVersion = change.Previous, activeVersion = change.Current });
        }
        catch (KeyNotFoundException ex)
        {
            await _auditService.RecordAsync(
                PromptActivateAction, OperatorUsername, AuditTarget, parameters, isSuccess: false, result: null, errorMessage: ex.Message);
            return NotFound(new { message = ex.Message });
        }
        catch (Exception ex)
        {
            return await FailAsync(ex, PromptActivateAction, parameters, "Erro ao ativar a versão do prompt");
        }
    }

    private async Task<ObjectResult> FailAsync(Exception ex, string action, object parameters, string message)
    {
        _logger.LogError(ex, "Falha na ação {Action} do assistente no Backoffice", action);
        await _auditService.RecordAsync(
            action, OperatorUsername, AuditTarget, parameters, isSuccess: false, result: null, errorMessage: ex.Message);
        return StatusCode(StatusCodes.Status500InternalServerError, new { message });
    }

    private static object? SettingsSnapshot(AssistantSettingsResponseDto? settings) => settings is null
        ? null
        : new
        {
            settings.Enabled,
            settings.Model,
            settings.DailyQuota,
            settings.MonthlyCostCapUsd,
            settings.ErrorAlertThresholdPercent
        };

    private static object SettingsSnapshot(AssistantSettingsUpdateRequestDto request) => new
    {
        request.Enabled,
        request.Model,
        request.DailyQuota,
        request.MonthlyCostCapUsd,
        request.ErrorAlertThresholdPercent
    };
}
