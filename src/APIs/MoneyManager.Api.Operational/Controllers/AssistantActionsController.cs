using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MoneyManager.Application.Services.Assistant;
using MoneyManager.Presentation.Extensions;

namespace MoneyManager.Presentation.Controllers;

/// <summary>
/// Alterações propostas pelo assistente financeiro (especificação 009): o usuário confirma ou
/// cancela no cartão de confirmação, fora do loop do modelo. Sem premium 403; proposta inexistente
/// ou de outro usuário 404; expirada, cancelada, já confirmada (no cancelamento) ou transação que
/// mudou depois da proposta 409, pelo <c>ExceptionHandlingMiddleware</c>.
/// </summary>
[ApiController]
[Route("api/assistant")]
[Authorize]
public class AssistantActionsController : ControllerBase
{
    private readonly IAssistantActionService _actionService;

    public AssistantActionsController(IAssistantActionService actionService)
    {
        _actionService = actionService;
    }

    /// <summary>Grava a alteração proposta. Confirmar de novo devolve o mesmo resultado sem gravar outra vez.</summary>
    [HttpPost("actions/{id}/confirm")]
    public async Task<IActionResult> Confirm(string id)
    {
        var action = await _actionService.ConfirmAsync(HttpContext.GetUserId(), id);
        return Ok(action);
    }

    /// <summary>Cancela a alteração proposta; nada é gravado.</summary>
    [HttpPost("actions/{id}/cancel")]
    public async Task<IActionResult> Cancel(string id)
    {
        var action = await _actionService.CancelAsync(HttpContext.GetUserId(), id);
        return Ok(action);
    }
}
