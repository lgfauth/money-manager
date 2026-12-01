using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using MoneyManager.Application.Services.Assistant;
using MoneyManager.Presentation.Extensions;

namespace MoneyManager.Presentation.RateLimiting;

/// <summary>
/// Rate limit das perguntas ao assistente: janela fixa de um minuto por usuário, com
/// <c>Assistant:RateLimitPerMinute</c> perguntas. Protege o provedor de rajadas; a cota diária é
/// outro limite, conferido no serviço. Depende de o rate limiter rodar depois da autenticação,
/// para conhecer o usuário; sem usuário, a partição é o IP.
/// </summary>
public sealed class AssistantRateLimiterPolicy : IRateLimiterPolicy<string>
{
    public const string PolicyName = "assistant";

    public const string RejectionMessage =
        "Você enviou muitas perguntas em sequência. Aguarde um minuto e tente novamente.";

    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    private readonly int _permitLimit;

    public AssistantRateLimiterPolicy(AssistantOptions options)
    {
        _permitLimit = Math.Max(1, options.RateLimitPerMinute);
    }

    public RateLimitPartition<string> GetPartition(HttpContext httpContext)
    {
        var userId = httpContext.GetUserId();
        var partitionKey = string.IsNullOrEmpty(userId)
            ? $"ip:{httpContext.Connection.RemoteIpAddress}"
            : $"user:{userId}";

        return RateLimitPartition.GetFixedWindowLimiter(partitionKey, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = _permitLimit,
            Window = Window,
            QueueLimit = 0
        });
    }

    /// <summary>Responde 429 no formato de erro da API, com <c>Retry-After</c> quando conhecido.</summary>
    public Func<OnRejectedContext, CancellationToken, ValueTask>? OnRejected { get; } = RejectAsync;

    private static async ValueTask RejectAsync(OnRejectedContext context, CancellationToken cancellationToken)
    {
        var response = context.HttpContext.Response;
        response.StatusCode = StatusCodes.Status429TooManyRequests;

        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
            response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);

        var body = ApiErrorResponseFactory.Create(context.HttpContext, StatusCodes.Status429TooManyRequests, RejectionMessage);
        await response.WriteAsJsonAsync(body, cancellationToken);
    }
}
