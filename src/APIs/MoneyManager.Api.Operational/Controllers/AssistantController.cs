using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.Services.Assistant;
using MoneyManager.Presentation.Extensions;

namespace MoneyManager.Presentation.Controllers;

/// <summary>
/// Assistente financeiro com ferramentas (especificação 009). Sem premium ativo responde 403 e,
/// com o assistente desligado, 503, pelo <c>ExceptionHandlingMiddleware</c>.
/// </summary>
[ApiController]
[Route("api/assistant")]
[Authorize]
public class AssistantController : ControllerBase
{
    private readonly IAssistantService _assistantService;
    private readonly IValidator<AssistantAskRequestDto> _askValidator;

    public AssistantController(IAssistantService assistantService, IValidator<AssistantAskRequestDto> askValidator)
    {
        _assistantService = assistantService;
        _askValidator = askValidator;
    }

    /// <summary>Faz uma pergunta em uma conversa nova e devolve a resposta completa.</summary>
    [HttpPost("conversations/messages")]
    public async Task<IActionResult> Ask([FromBody] AssistantAskRequestDto? request)
    {
        request ??= new AssistantAskRequestDto();

        var validation = await _askValidator.ValidateAsync(request);
        if (!validation.IsValid)
            return this.ApiValidationError(validation.Errors, "Pergunta inválida.");

        var answer = await _assistantService.AskAsync(HttpContext.GetUserId(), null, request, HttpContext.RequestAborted);
        return Ok(answer);
    }
}
