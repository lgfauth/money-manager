using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.Services.Assistant;
using MoneyManager.Presentation.Extensions;
using MoneyManager.Presentation.RateLimiting;

namespace MoneyManager.Presentation.Controllers;

/// <summary>
/// Assistente financeiro com ferramentas (especificação 009). Os limites de acesso viram status
/// HTTP no <c>ExceptionHandlingMiddleware</c>: sem premium 403, sem consentimento 428, cota do dia
/// esgotada 429, pergunta em andamento 409, desligado ou teto de custo do mês atingido 503.
/// </summary>
[ApiController]
[Route("api/assistant")]
[Authorize]
public class AssistantController : ControllerBase
{
    private readonly IAssistantService _assistantService;
    private readonly IAssistantAccessService _accessService;
    private readonly IValidator<AssistantAskRequestDto> _askValidator;
    private readonly IValidator<AssistantConsentRequestDto> _consentValidator;

    public AssistantController(
        IAssistantService assistantService,
        IAssistantAccessService accessService,
        IValidator<AssistantAskRequestDto> askValidator,
        IValidator<AssistantConsentRequestDto> consentValidator)
    {
        _assistantService = assistantService;
        _accessService = accessService;
        _askValidator = askValidator;
        _consentValidator = consentValidator;
    }

    /// <summary>
    /// Faz uma pergunta em uma conversa nova e devolve a resposta completa. Limitada por usuário
    /// por minuto (política <see cref="AssistantRateLimiterPolicy.PolicyName"/>).
    /// </summary>
    [HttpPost("conversations/messages")]
    [EnableRateLimiting(AssistantRateLimiterPolicy.PolicyName)]
    public async Task<IActionResult> Ask([FromBody] AssistantAskRequestDto? request)
    {
        request ??= new AssistantAskRequestDto();

        var validation = await _askValidator.ValidateAsync(request);
        if (!validation.IsValid)
            return this.ApiValidationError(validation.Errors, "Pergunta inválida.");

        var answer = await _assistantService.AskAsync(HttpContext.GetUserId(), null, request, HttpContext.RequestAborted);
        return Ok(answer);
    }

    /// <summary>
    /// Perguntas usadas e restantes no dia, horário de renovação, disponibilidade (ligado e teto de
    /// custo) e situação do consentimento.
    /// </summary>
    [HttpGet("quota")]
    public async Task<IActionResult> GetQuota()
    {
        var status = await _accessService.GetStatusAsync(HttpContext.GetUserId());
        return Ok(status);
    }

    /// <summary>Registra o aceite do consentimento do assistente na versão informada.</summary>
    [HttpPost("consent")]
    public async Task<IActionResult> AcceptConsent([FromBody] AssistantConsentRequestDto? request)
    {
        request ??= new AssistantConsentRequestDto();

        var validation = await _consentValidator.ValidateAsync(request);
        if (!validation.IsValid)
            return this.ApiValidationError(validation.Errors, "Aceite inválido.");

        var status = await _accessService.AcceptConsentAsync(HttpContext.GetUserId(), request);
        return Ok(status);
    }
}
