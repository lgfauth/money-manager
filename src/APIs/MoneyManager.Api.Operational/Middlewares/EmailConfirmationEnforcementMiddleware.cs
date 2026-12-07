using Microsoft.AspNetCore.Authorization;
using MoneyManager.Application.Services;
using MoneyManager.Presentation.Extensions;

namespace MoneyManager.Presentation.Middlewares;

/// <summary>
/// Com <c>EmailConfirmation:EnforceAfterDeadline</c> ligado, recusa com 403
/// <c>email_not_confirmed</c> as requisições autenticadas de quem passou do prazo sem confirmar o
/// e-mail. Passam sempre: rotas anônimas ou sem exigência de autenticação e as ações marcadas com
/// <see cref="AllowUnconfirmedEmailAttribute"/>. Fica depois de <c>UseAuthentication</c>.
/// </summary>
public class EmailConfirmationEnforcementMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<EmailConfirmationEnforcementMiddleware> _logger;

    public EmailConfirmationEnforcementMiddleware(
        RequestDelegate next,
        ILogger<EmailConfirmationEnforcementMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context, IEmailConfirmationEnforcementService enforcementService)
    {
        if (enforcementService.IsEnabled && RequiresConfirmedEmail(context))
        {
            var userId = context.GetUserId();
            if (await enforcementService.IsBlockedAsync(userId))
            {
                _logger.LogInformation(
                    "Requisição recusada por e-mail não confirmado no prazo para o usuário {UserId}", userId);
                await WriteBlockedResponseAsync(context);
                return;
            }
        }

        await _next(context);
    }

    /// <summary>Requisição autenticada a uma rota protegida que não está na lista de exceções.</summary>
    public static bool RequiresConfirmedEmail(HttpContext context)
    {
        if (context.User.Identity?.IsAuthenticated != true)
            return false;

        var metadata = context.GetEndpoint()?.Metadata;
        if (metadata == null)
            return false;

        return metadata.GetMetadata<IAllowAnonymous>() == null
            && metadata.GetMetadata<IAuthorizeData>() != null
            && metadata.GetMetadata<AllowUnconfirmedEmailAttribute>() == null;
    }

    private static Task WriteBlockedResponseAsync(HttpContext context)
    {
        var response = ApiErrorResponseFactory.CreateWithCode(
            context,
            StatusCodes.Status403Forbidden,
            EmailConfirmationEnforcementService.BlockedMessage,
            EmailConfirmationEnforcementService.BlockedErrorCode);

        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return context.Response.WriteAsJsonAsync(response);
    }
}
