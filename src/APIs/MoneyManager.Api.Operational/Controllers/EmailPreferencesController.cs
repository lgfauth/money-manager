using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.Services;
using MoneyManager.Application.Services.Email;
using MoneyManager.Presentation.Extensions;
using MoneyManager.Presentation.RateLimiting;

namespace MoneyManager.Presentation.Controllers;

/// <summary>
/// Preferências de e-mail sem login, pelo token do link do e-mail (especificação 014). O token
/// nunca vai para o log. Por serem anônimas, as rotas não passam pelo bloqueio de e-mail não
/// confirmado: o link funciona também aberto com a sessão de uma conta bloqueada.
/// </summary>
[ApiController]
[Route("api/email-preferences")]
[AllowAnonymous]
[EnableRateLimiting(EmailPreferencesRateLimiterPolicy.PolicyName)]
public class EmailPreferencesController : ControllerBase
{
    private readonly IInactivityReminderOptOutService _optOutService;
    private readonly IValidator<InactivityReminderOptOutRequestDto> _optOutValidator;
    private readonly EmailOptions _emailOptions;

    public EmailPreferencesController(
        IInactivityReminderOptOutService optOutService,
        IValidator<InactivityReminderOptOutRequestDto> optOutValidator,
        EmailOptions emailOptions)
    {
        _optOutService = optOutService;
        _optOutValidator = optOutValidator;
        _emailOptions = emailOptions;
    }

    /// <summary>
    /// Desativação pela página do Web. Token recusado sai pelo <c>ExceptionHandlingMiddleware</c>
    /// com <c>400</c> e o código (<c>token_invalid</c> ou <c>token_expired</c>).
    /// </summary>
    [HttpPost("inactivity-reminders/opt-out")]
    public async Task<IActionResult> OptOut([FromBody] InactivityReminderOptOutRequestDto request)
    {
        var validation = await _optOutValidator.ValidateAsync(request);
        if (!validation.IsValid)
            return this.ApiValidationError(validation.Errors);

        var result = await _optOutService.OptOutByTokenAsync(request.Token);
        return Ok(result);
    }

    /// <summary>
    /// Cancelamento em um clique (RFC 8058), chamado pelo provedor de e-mail com o endereço do
    /// cabeçalho <c>List-Unsubscribe</c> e o corpo <c>List-Unsubscribe=One-Click</c>. Responde
    /// sempre <c>200</c> sem corpo, para não revelar se o token existe; o corpo não é exigido.
    /// </summary>
    [HttpPost("inactivity-reminders/one-click")]
    public async Task<IActionResult> OneClick([FromQuery] string? token)
    {
        await _optOutService.TryOptOutByTokenAsync(token);
        return Ok();
    }

    /// <summary>
    /// Cliente de e-mail sem o clique único que abre o endereço do cabeçalho no navegador: leva à
    /// página de desativação do Web, sem alterar nada (só o <c>POST</c> desativa).
    /// </summary>
    [HttpGet("inactivity-reminders/one-click")]
    public IActionResult OneClickPage([FromQuery] string? token)
        => Redirect(InactivityReminderOptOutService.BuildOptOutPageLink(_emailOptions.WebBaseUrl, token ?? string.Empty));
}
