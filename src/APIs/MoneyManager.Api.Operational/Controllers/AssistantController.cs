using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.DTOs.Response;
using MoneyManager.Application.Services.Assistant;
using MoneyManager.Presentation.Extensions;
using MoneyManager.Presentation.RateLimiting;
using MoneyManager.Presentation.Streaming;

namespace MoneyManager.Presentation.Controllers;

/// <summary>
/// Assistente financeiro com ferramentas (especificação 009). A pergunta é respondida em streaming
/// (SSE). Antes de o stream abrir, os limites de acesso viram status HTTP no
/// <c>ExceptionHandlingMiddleware</c>: sem premium 403, sem consentimento 428, cota do dia esgotada
/// 429, pergunta em andamento 409, desligado ou teto de custo do mês atingido 503, conversa
/// inexistente 404. Depois de aberto, falhas viram o evento <c>error</c>.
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
    private readonly ILogger<AssistantController> _logger;

    public AssistantController(
        IAssistantService assistantService,
        IAssistantAccessService accessService,
        IValidator<AssistantAskRequestDto> askValidator,
        IValidator<AssistantConsentRequestDto> consentValidator,
        ILogger<AssistantController> logger)
    {
        _assistantService = assistantService;
        _accessService = accessService;
        _askValidator = askValidator;
        _consentValidator = consentValidator;
        _logger = logger;
    }

    /// <summary>
    /// Faz uma pergunta em uma conversa nova e responde em SSE (<c>tool_start</c>, <c>tool_end</c>,
    /// <c>text_delta</c>, <c>done</c>, <c>error</c>). Limitada por usuário por minuto (política
    /// <see cref="AssistantRateLimiterPolicy.PolicyName"/>).
    /// </summary>
    [HttpPost("conversations/messages")]
    [EnableRateLimiting(AssistantRateLimiterPolicy.PolicyName)]
    public Task<IActionResult> Ask([FromBody] AssistantAskRequestDto? request)
        => StreamAnswerAsync(null, request);

    /// <summary>Continua uma conversa do usuário (404 se não existir ou for de outro usuário).</summary>
    [HttpPost("conversations/{id}/messages")]
    [EnableRateLimiting(AssistantRateLimiterPolicy.PolicyName)]
    public Task<IActionResult> AskInConversation(string id, [FromBody] AssistantAskRequestDto? request)
        => StreamAnswerAsync(id, request);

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

    private async Task<IActionResult> StreamAnswerAsync(string? conversationId, AssistantAskRequestDto? request)
    {
        request ??= new AssistantAskRequestDto();

        var validation = await _askValidator.ValidateAsync(request);
        if (!validation.IsValid)
            return this.ApiValidationError(validation.Errors, "Pergunta inválida.");

        var writer = new SseAssistantEventWriter(Response);
        var aborted = HttpContext.RequestAborted;

        try
        {
            // Exceções antes de o stream abrir seguem para o middleware, que responde com o status HTTP
            await _assistantService.AskAsync(HttpContext.GetUserId(), conversationId, request, writer, aborted);
        }
        catch (OperationCanceledException) when (aborted.IsCancellationRequested)
        {
            // Cliente desconectou: a pergunta já saiu de Processing e não há a quem responder
        }
        catch (Exception ex) when (writer.IsOpen && !aborted.IsCancellationRequested)
        {
            // Falha depois de o 200 ter sido enviado: o status não muda mais, então vira evento
            _logger.LogError(ex, "Falha no streaming do assistente depois de aberto: {ExceptionType}", ex.GetType().Name);
            await TryWriteErrorAsync(writer, aborted);
        }
        catch (Exception) when (writer.IsOpen)
        {
            // Já aberto e o cliente saiu: nada a escrever
        }

        return new EmptyResult();
    }

    private async Task TryWriteErrorAsync(SseAssistantEventWriter writer, CancellationToken cancellationToken)
    {
        try
        {
            await writer.WriteAsync(
                new AssistantErrorEvent(null, null, "Error", AssistantService.ErrorCodes.InternalError, AssistantService.ErrorMessage),
                cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Não foi possível enviar o evento de erro do assistente");
        }
    }
}
