using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.Services;
using FluentValidation;
using MoneyManager.Domain.Interfaces;
using MoneyManager.Presentation.Extensions;

namespace MoneyManager.Presentation.Controllers;

[ApiController]
[Route("api/[controller]")]
public class AuthController : ControllerBase
{
    private readonly IAuthService _authService;
    private readonly IValidator<RegisterRequestDto> _registerValidator;
    private readonly IValidator<LoginRequestDto> _loginValidator;
    private readonly ITokenBlacklistService _blacklist;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IUserPresenceService _presenceService;
    private readonly ILogger<AuthController> _logger;

    public AuthController(
        IAuthService authService,
        IValidator<RegisterRequestDto> registerValidator,
        IValidator<LoginRequestDto> loginValidator,
        ITokenBlacklistService blacklist,
        IUnitOfWork unitOfWork,
        IUserPresenceService presenceService,
        ILogger<AuthController> logger)
    {
        _authService = authService;
        _registerValidator = registerValidator;
        _loginValidator = loginValidator;
        _blacklist = blacklist;
        _unitOfWork = unitOfWork;
        _presenceService = presenceService;
        _logger = logger;
    }

    [HttpPost("register")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> Register([FromBody] RegisterRequestDto request)
    {
        var validation = await _registerValidator.ValidateAsync(request);
        if (!validation.IsValid)
            return this.ApiValidationError(validation.Errors);

        try
        {
            // Após registro, faz login automático para criar a sessão via cookie
            var registered = await _authService.RegisterAsync(request);
            var loggedIn = await _authService.LoginAsync(new LoginRequestDto { Email = request.Email, Password = request.Password });

            // O cadastro conta como login na presença; falha ao gravar não impede o acesso
            await _presenceService.RecordLoginAsync(loggedIn.Id, UserAgent());

            SetAuthCookies(loggedIn.Token!, loggedIn.RefreshToken!);

            // Token também retornado no body para suporte a browsers que bloqueiam cookies cross-origin (ex: Safari ITP)
            return Created(string.Empty, new { registered.Id, registered.Name, registered.Email, Token = loggedIn.Token });
        }
        catch (Exception ex)
        {
            return this.ApiBadRequest(ex.Message);
        }
    }

    [HttpPost("login")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> Login([FromBody] LoginRequestDto request)
    {
        var validation = await _loginValidator.ValidateAsync(request);
        if (!validation.IsValid)
            return this.ApiValidationError(validation.Errors);

        try
        {
            var result = await _authService.LoginAsync(request);

            // Só depois do login bem-sucedido; falha ao gravar a presença não impede o acesso
            await _presenceService.RecordLoginAsync(result.Id, UserAgent());

            SetAuthCookies(result.Token!, result.RefreshToken!);

            // Token também retornado no body para suporte a browsers que bloqueiam cookies cross-origin (ex: Safari ITP)
            return Ok(new { result.Id, result.Name, result.Email, Token = result.Token });
        }
        catch (Exception ex)
        {
            return this.ApiUnauthorized(ex.Message);
        }
    }

    // Sem o rate limit "auth": o Web renova a sessão durante o uso, e o token é de uso único (rotação)
    [HttpPost("refresh")]
    public async Task<IActionResult> Refresh()
    {
        var refreshToken = Request.Cookies["mm_refresh_token"];
        if (string.IsNullOrEmpty(refreshToken))
            return this.ApiUnauthorized("Refresh token não encontrado");

        try
        {
            var result = await _authService.RefreshTokenAsync(refreshToken);

            // Renovação conta como acesso, não como login; falha ao gravar não impede a renovação
            await _presenceService.RecordSessionRefreshAsync(result.Id, UserAgent());

            SetAuthCookies(result.Token!, result.RefreshToken!);

            // Token no body para o Web atualizar o token da sessão (mesmo motivo do login)
            return Ok(new { result.Id, result.Name, result.Email, Token = result.Token });
        }
        catch (UnauthorizedAccessException ex)
        {
            return this.ApiUnauthorized(ex.Message);
        }
    }

    [HttpGet("me")]
    [Authorize]
    public async Task<IActionResult> Me()
    {
        var userId = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        var name = User.FindFirst(System.Security.Claims.ClaimTypes.Name)?.Value;
        var email = User.FindFirst(System.Security.Claims.ClaimTypes.Email)?.Value;

        var bankMcpKeyExpired = false;
        if (!string.IsNullOrEmpty(userId))
        {
            var user = await _unitOfWork.Users.GetByIdAsync(userId);
            bankMcpKeyExpired = user?.BankMcpKeyExpiredAt.HasValue == true;
        }

        return Ok(new { Id = userId, Name = name, Email = email, BankMcpKeyExpired = bankMcpKeyExpired });
    }

    [HttpPost("logout")]
    [Authorize]
    public async Task<IActionResult> Logout()
    {
        // Limpa o refresh token para que a sessão não seja renovada depois do logout. Uma falha
        // aqui não impede o encerramento: fica no log e os cookies são removidos mesmo assim.
        var userId = HttpContext.GetUserId();
        try
        {
            if (!string.IsNullOrEmpty(userId))
                await _authService.RevokeRefreshTokenAsync(userId);
        }
        catch (Exception ex)
        {
            _logger.LogWarning("Falha ao revogar o refresh token no logout do usuário {UserId}: {ErrorType}",
                userId, ex.GetType().Name);
        }

        // Revoga o access token atual para que não seja reutilizado antes de expirar e remove os cookies
        HttpContext.EndSession(_blacklist);
        return NoContent();
    }

    private string? UserAgent() => Request.Headers.UserAgent.ToString();

    private void SetAuthCookies(string accessToken, string refreshToken)
    {
        Response.Cookies.Append("mm_access_token", accessToken, new CookieOptions
        {
            HttpOnly = true,
            Secure = true,
            SameSite = SameSiteMode.None,
            Expires = DateTimeOffset.UtcNow.AddHours(1)
        });

        Response.Cookies.Append("mm_refresh_token", refreshToken, new CookieOptions
        {
            HttpOnly = true,
            Secure = true,
            SameSite = SameSiteMode.None,
            Expires = DateTimeOffset.UtcNow.AddDays(7)
        });
    }
}
