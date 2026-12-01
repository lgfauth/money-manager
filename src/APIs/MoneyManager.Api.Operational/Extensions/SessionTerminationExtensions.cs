using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using MoneyManager.Application.Services;

namespace MoneyManager.Presentation.Extensions;

/// <summary>
/// Encerramento da sessão no backend, usado pelo logout e pela exclusão de conta.
/// </summary>
public static class SessionTerminationExtensions
{
    public const string AccessTokenCookie = "mm_access_token";
    public const string RefreshTokenCookie = "mm_refresh_token";

    /// <summary>
    /// Revoga o access token atual (pelo <c>jti</c>, até a expiração) para que não seja
    /// reutilizado, e remove os cookies de acesso e de renovação.
    /// </summary>
    public static void EndSession(this HttpContext context, ITokenBlacklistService blacklist)
    {
        var jti = context.User.FindFirst(JwtRegisteredClaimNames.Jti)?.Value;
        var expClaim = context.User.FindFirst(ClaimTypes.Expiration)?.Value
                    ?? context.User.FindFirst("exp")?.Value;
        if (jti != null && long.TryParse(expClaim, out var expUnix))
        {
            var expiry = DateTimeOffset.FromUnixTimeSeconds(expUnix).UtcDateTime;
            blacklist.Revoke(jti, expiry);
        }

        context.Response.Cookies.Delete(AccessTokenCookie, new CookieOptions { HttpOnly = true, Secure = true, SameSite = SameSiteMode.None });
        context.Response.Cookies.Delete(RefreshTokenCookie, new CookieOptions { HttpOnly = true, Secure = true, SameSite = SameSiteMode.None });
    }
}
