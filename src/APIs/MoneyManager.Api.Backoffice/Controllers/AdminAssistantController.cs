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
/// Configurações e versões do system prompt do assistente financeiro (especificação 009). Leitura
/// para qualquer papel; alteração só para Admin, sempre com registro de auditoria (valor anterior e
/// novo; do prompt, só a versão, nunca o conteúdo).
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

    private readonly IAssistantAdminService _adminService;
    private readonly IValidator<AssistantSettingsUpdateRequestDto> _settingsValidator;
    private readonly IValidator<AssistantPromptCreateRequestDto> _promptValidator;
    private readonly AdminAuditService _auditService;
    private readonly ILogger<AdminAssistantController> _logger;

    public AdminAssistantController(
        IAssistantAdminService adminService,
        IValidator<AssistantSettingsUpdateRequestDto> settingsValidator,
        IValidator<AssistantPromptCreateRequestDto> promptValidator,
        AdminAuditService auditService,
        ILogger<AdminAssistantController> logger)
    {
        _adminService = adminService;
        _settingsValidator = settingsValidator;
        _promptValidator = promptValidator;
        _auditService = auditService;
        _logger = logger;
    }

    private string OperatorUsername => User.Identity?.Name ?? "unknown";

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
