using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using MoneyManager.Presentation.Extensions;

namespace MoneyManager.Presentation.RateLimiting;

/// <summary>
/// Rate limit dos endpoints públicos de preferências de e-mail (desativação dos lembretes pelo
/// link e em um clique): janela fixa de um minuto por IP. Fica separado do limite <c>auth</c>,
/// que é global, para que os pedidos dos provedores de e-mail (cancelamento em um clique) não
/// disputem o limite com o login.
/// </summary>
public sealed class EmailPreferencesRateLimiterPolicy : IRateLimiterPolicy<string>
{
    public const string PolicyName = "email-preferences";
    public const int PermitLimit = 20;

    public const string RejectionMessage = "Muitas tentativas em sequência. Aguarde um minuto e tente novamente.";

    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    public RateLimitPartition<string> GetPartition(HttpContext httpContext)
        => RateLimitPartition.GetFixedWindowLimiter(
            $"ip:{httpContext.Connection.RemoteIpAddress}",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = PermitLimit,
                Window = Window,
                QueueLimit = 0
            });

    /// <summary>Responde 429 no formato de erro da API.</summary>
    public Func<OnRejectedContext, CancellationToken, ValueTask>? OnRejected { get; } = RejectAsync;

    private static async ValueTask RejectAsync(OnRejectedContext context, CancellationToken cancellationToken)
    {
        var response = context.HttpContext.Response;
        response.StatusCode = StatusCodes.Status429TooManyRequests;
        var body = ApiErrorResponseFactory.Create(context.HttpContext, StatusCodes.Status429TooManyRequests, RejectionMessage);
        await response.WriteAsJsonAsync(body, cancellationToken);
    }
}
