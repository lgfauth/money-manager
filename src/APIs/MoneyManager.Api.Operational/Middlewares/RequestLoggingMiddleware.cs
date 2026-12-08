using System.Security.Claims;
using Microsoft.AspNetCore.Http.Extensions;
using MoneyManager.Observability;

namespace MoneyManager.Presentation.Middlewares;

public class RequestLoggingMiddleware
{
    private readonly RequestDelegate _next;

    public RequestLoggingMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var processLogger = context.RequestServices.GetRequiredService<IProcessLogger>();

        var request = context.Request;
        processLogger.Start($"{request.Method} {request.Path}", new Dictionary<string, object?>
        {
            ["source"] = "Api",
            ["httpMethod"] = request.Method,
            ["path"] = request.Path.Value,
            ["queryString"] = SanitizeQueryString(request.QueryString)
        });

        Exception? caughtException = null;
        try
        {
            await _next(context);
        }
        catch (Exception ex)
        {
            caughtException = ex;
            throw;
        }
        finally
        {
            var userId = context.User?.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (!string.IsNullOrEmpty(userId))
                processLogger.AddContext("userId", userId);

            processLogger.AddContext("statusCode", context.Response.StatusCode);

            var success = caughtException == null && context.Response.StatusCode < 500;
            processLogger.Finish(success, caughtException);
        }
    }

    /// <summary>Parâmetros da query string cujo valor nunca vai para o log (ex.: token de links de e-mail).</summary>
    public static readonly IReadOnlySet<string> SensitiveQueryKeys =
        new HashSet<string>(["token"], StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Query string para o log, com o valor dos parâmetros sensíveis trocado por <c>***</c>;
    /// <c>null</c> quando não há query string.
    /// </summary>
    public static string? SanitizeQueryString(QueryString queryString)
    {
        if (!queryString.HasValue)
            return null;

        var parameters = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(queryString.Value);
        var builder = new QueryBuilder();
        foreach (var (key, values) in parameters)
        {
            if (SensitiveQueryKeys.Contains(key))
                builder.Add(key, "***");
            else
                builder.Add(key, values.Select(value => value ?? string.Empty));
        }

        return builder.ToQueryString().Value;
    }
}
