using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.Services.Assistant;
using MoneyManager.Presentation.Extensions;

namespace MoneyManager.Presentation.Controllers;

/// <summary>
/// Alterações propostas pelo assistente financeiro (especificação 009): o usuário confirma ou
/// cancela no cartão de confirmação, fora do loop do modelo. Sem premium 403; proposta inexistente
/// ou de outro usuário 404; expirada, cancelada, já confirmada (no cancelamento) ou transação que
/// mudou depois da proposta 409, pelo <c>ExceptionHandlingMiddleware</c>. Num lote (especificação
/// 010), o corpo opcional da confirmação escolhe as transações; lista vazia, id inválido ou fora do
/// lote 400.
/// </summary>
[ApiController]
[Route("api/assistant")]
[Authorize]
public class AssistantActionsController : ControllerBase
{
    private readonly IAssistantActionService _actionService;
    private readonly IValidator<ConfirmAssistantActionRequestDto> _confirmValidator;

    public AssistantActionsController(
        IAssistantActionService actionService,
        IValidator<ConfirmAssistantActionRequestDto> confirmValidator)
    {
        _actionService = actionService;
        _confirmValidator = confirmValidator;
    }

    /// <summary>
    /// Grava a alteração proposta. Confirmar de novo devolve o mesmo resultado sem gravar outra vez.
    /// Num lote, <c>transactionIds</c> escolhe as transações; sem corpo, todas.
    /// </summary>
    [HttpPost("actions/{id}/confirm")]
    public async Task<IActionResult> Confirm(
        string id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] ConfirmAssistantActionRequestDto? request = null)
    {
        if (request is not null)
        {
            var validation = await _confirmValidator.ValidateAsync(request);
            if (!validation.IsValid)
                return this.ApiValidationError(validation.Errors, "Seleção inválida.");
        }

        var action = await _actionService.ConfirmAsync(HttpContext.GetUserId(), id, request?.TransactionIds);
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
