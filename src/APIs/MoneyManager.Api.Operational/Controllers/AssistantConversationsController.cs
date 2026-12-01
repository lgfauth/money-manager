using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.Services.Assistant;
using MoneyManager.Presentation.Extensions;

namespace MoneyManager.Presentation.Controllers;

/// <summary>
/// Conversas e avaliações do assistente financeiro (especificação 009): listar, abrir, renomear,
/// excluir e avaliar respostas. Sem premium 403; conversa ou mensagem inexistente, excluída ou de
/// outro usuário 404, pelo <c>ExceptionHandlingMiddleware</c>.
/// </summary>
[ApiController]
[Route("api/assistant")]
[Authorize]
public class AssistantConversationsController : ControllerBase
{
    private readonly IAssistantConversationService _conversationService;
    private readonly IValidator<AssistantConversationListRequestDto> _listValidator;
    private readonly IValidator<AssistantConversationRenameRequestDto> _renameValidator;
    private readonly IValidator<AssistantFeedbackRequestDto> _feedbackValidator;

    public AssistantConversationsController(
        IAssistantConversationService conversationService,
        IValidator<AssistantConversationListRequestDto> listValidator,
        IValidator<AssistantConversationRenameRequestDto> renameValidator,
        IValidator<AssistantFeedbackRequestDto> feedbackValidator)
    {
        _conversationService = conversationService;
        _listValidator = listValidator;
        _renameValidator = renameValidator;
        _feedbackValidator = feedbackValidator;
    }

    /// <summary>Conversas do usuário, da mais recente para a mais antiga (<c>page</c>, <c>pageSize</c> até 50).</summary>
    [HttpGet("conversations")]
    public async Task<IActionResult> GetConversations([FromQuery] AssistantConversationListRequestDto request)
    {
        var validation = await _listValidator.ValidateAsync(request);
        if (!validation.IsValid)
            return this.ApiValidationError(validation.Errors, "Paginação inválida.");

        var page = await _conversationService.GetConversationsAsync(HttpContext.GetUserId(), request.Page, request.PageSize);
        return Ok(page);
    }

    /// <summary>Histórico da conversa, com textos, tabelas e avaliações.</summary>
    [HttpGet("conversations/{id}/messages")]
    public async Task<IActionResult> GetMessages(string id)
    {
        var history = await _conversationService.GetMessagesAsync(HttpContext.GetUserId(), id);
        return Ok(history);
    }

    /// <summary>Renomeia a conversa (título de 1 a 60 caracteres).</summary>
    [HttpPatch("conversations/{id}")]
    public async Task<IActionResult> Rename(string id, [FromBody] AssistantConversationRenameRequestDto? request)
    {
        request ??= new AssistantConversationRenameRequestDto();
        var validation = await _renameValidator.ValidateAsync(request);
        if (!validation.IsValid)
            return this.ApiValidationError(validation.Errors, "Título inválido.");

        var conversation = await _conversationService.RenameAsync(HttpContext.GetUserId(), id, request.Title);
        return Ok(conversation);
    }

    /// <summary>Exclui a conversa (soft delete).</summary>
    [HttpDelete("conversations/{id}")]
    public async Task<IActionResult> Delete(string id)
    {
        await _conversationService.DeleteAsync(HttpContext.GetUserId(), id);
        return NoContent();
    }

    /// <summary>Grava ou altera a avaliação (👍/👎) de uma resposta do assistente.</summary>
    [HttpPost("messages/{id}/feedback")]
    public async Task<IActionResult> SetFeedback(string id, [FromBody] AssistantFeedbackRequestDto? request)
    {
        request ??= new AssistantFeedbackRequestDto();
        var validation = await _feedbackValidator.ValidateAsync(request);
        if (!validation.IsValid)
            return this.ApiValidationError(validation.Errors, "Avaliação inválida.");

        var feedback = await _conversationService.SetFeedbackAsync(HttpContext.GetUserId(), id, request);
        return Ok(feedback);
    }
}
