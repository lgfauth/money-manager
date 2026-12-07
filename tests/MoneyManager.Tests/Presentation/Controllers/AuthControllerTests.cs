using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.Extensions.Logging;
using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.DTOs.Response;
using MoneyManager.Application.Services;
using MoneyManager.Application.Validators;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Exceptions;
using MoneyManager.Domain.Interfaces;
using MoneyManager.Presentation.Controllers;
using MoneyManager.Tests.Application.Services;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace MoneyManager.Tests.Presentation.Controllers;

public class AuthControllerTests
{
    private const string UserId = "6650a1b2c3d4e5f6a7b8c9d0";
    private const string Email = "pessoa@exemplo.com";
    private const string Password = "SenhaForte#2026";
    private const string UserAgent =
        "Mozilla/5.0 (iPhone; CPU iPhone OS 18_1 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.1 Mobile/15E148 Safari/604.1";

    private readonly IAuthService _authService = Substitute.For<IAuthService>();
    private readonly IUserPresenceService _presenceService = Substitute.For<IUserPresenceService>();
    private readonly IEmailConfirmationService _emailConfirmation = Substitute.For<IEmailConfirmationService>();
    private readonly IPasswordResetService _passwordReset = Substitute.For<IPasswordResetService>();
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly ITokenBlacklistService _blacklist = Substitute.For<ITokenBlacklistService>();
    private readonly ILogger<AuthController> _logger = Substitute.For<ILogger<AuthController>>();
    private readonly DefaultHttpContext _httpContext = new();

    public AuthControllerTests()
    {
        _httpContext.Request.Headers.UserAgent = UserAgent;
    }

    // --- Login ---

    [Fact]
    public async Task Login_WhenSuccessful_ShouldRecordPresenceWithUserAgentAndSetCookies()
    {
        // Arrange
        _authService.LoginAsync(Arg.Any<LoginRequestDto>()).Returns(AuthResult());

        // Act
        var result = await CreateController(_presenceService).Login(LoginRequest());

        // Assert
        Assert.IsType<OkObjectResult>(result);
        await _presenceService.Received(1).RecordLoginAsync(UserId, UserAgent);
        await _presenceService.DidNotReceiveWithAnyArgs().RecordSessionRefreshAsync(default!, default);
        Assert.Contains(SetCookieHeaders(), h => h.StartsWith("mm_access_token=", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Login_WithWrongPasswordOrUnknownEmail_ShouldNotRecordPresence()
    {
        // Arrange
        _authService.LoginAsync(Arg.Any<LoginRequestDto>()).ThrowsAsync(new InvalidOperationException("Invalid credentials"));

        // Act
        var result = await CreateController(_presenceService).Login(LoginRequest());

        // Assert
        Assert.Equal(StatusCodes.Status401Unauthorized, StatusCode(result));
        await _presenceService.DidNotReceiveWithAnyArgs().RecordLoginAsync(default!, default);
    }

    [Fact]
    public async Task Login_WithInvalidPayload_ShouldNotCallLoginNorRecordPresence()
    {
        // Act
        var result = await CreateController(_presenceService).Login(new LoginRequestDto { Email = "invalido", Password = "" });

        // Assert
        Assert.Equal(StatusCodes.Status400BadRequest, StatusCode(result));
        await _authService.DidNotReceiveWithAnyArgs().LoginAsync(default!);
        await _presenceService.DidNotReceiveWithAnyArgs().RecordLoginAsync(default!, default);
    }

    [Fact]
    public async Task Login_WhenPresenceRepositoryFails_ShouldStillSucceedWithCookies()
    {
        // Arrange — serviço real com o repositório falhando
        _authService.LoginAsync(Arg.Any<LoginRequestDto>()).Returns(AuthResult());
        var repository = Substitute.For<IUserPresenceRepository>();
        repository.RecordLoginAsync(default!, default, default!, default)
            .ReturnsForAnyArgs(Task.FromException(new TimeoutException()));
        _unitOfWork.UserPresences.Returns(repository);
        var realService = new UserPresenceService(
            _unitOfWork,
            new FixedTimeProvider(new DateTimeOffset(2026, 12, 7, 15, 0, 0, TimeSpan.Zero)),
            Substitute.For<ILogger<UserPresenceService>>());

        // Act
        var result = await CreateController(realService).Login(LoginRequest());

        // Assert
        Assert.IsType<OkObjectResult>(result);
        await repository.Received(1).RecordLoginAsync(UserId, Arg.Any<DateTime>(), "2026-12-07", UserPlatform.Mobile);
        Assert.Contains(SetCookieHeaders(), h => h.StartsWith("mm_refresh_token=", StringComparison.Ordinal));
    }

    // --- Cadastro ---

    [Fact]
    public async Task Register_WhenSuccessful_ShouldRecordOneLoginForTheNewUser()
    {
        // Arrange
        _authService.RegisterAsync(Arg.Any<RegisterRequestDto>())
            .Returns(new AuthResponseDto { Id = UserId, Name = "Pessoa", Email = Email });
        _authService.LoginAsync(Arg.Any<LoginRequestDto>()).Returns(AuthResult());

        // Act
        var result = await CreateController(_presenceService).Register(RegisterRequest());

        // Assert — o cadastro conta como um login
        Assert.IsType<CreatedResult>(result);
        await _presenceService.Received(1).RecordLoginAsync(UserId, UserAgent);
    }

    [Fact]
    public async Task Register_WithEmailAlreadyRegistered_ShouldNotRecordPresence()
    {
        // Arrange
        _authService.RegisterAsync(Arg.Any<RegisterRequestDto>())
            .ThrowsAsync(new InvalidOperationException("Email already registered"));

        // Act
        var result = await CreateController(_presenceService).Register(RegisterRequest());

        // Assert
        Assert.Equal(StatusCodes.Status400BadRequest, StatusCode(result));
        await _authService.DidNotReceiveWithAnyArgs().LoginAsync(default!);
        await _presenceService.DidNotReceiveWithAnyArgs().RecordLoginAsync(default!, default);
    }

    [Fact]
    public async Task Register_WithoutUserAgent_ShouldRecordPresenceWithEmptyUserAgent()
    {
        // Arrange
        _httpContext.Request.Headers.Remove("User-Agent");
        _authService.RegisterAsync(Arg.Any<RegisterRequestDto>())
            .Returns(new AuthResponseDto { Id = UserId, Name = "Pessoa", Email = Email });
        _authService.LoginAsync(Arg.Any<LoginRequestDto>()).Returns(AuthResult());

        // Act
        await CreateController(_presenceService).Register(RegisterRequest());

        // Assert — o serviço classifica User-Agent vazio como plataforma desconhecida
        await _presenceService.Received(1).RecordLoginAsync(UserId, Arg.Is<string?>(ua => string.IsNullOrEmpty(ua)));
    }

    // --- Renovação de sessão ---

    [Fact]
    public async Task Refresh_WithValidCookie_ShouldReturnTokenInBodyRotateCookiesAndRecordAccess()
    {
        // Arrange
        _httpContext.Request.Headers.Cookie = "mm_refresh_token=refresh-antigo";
        _authService.RefreshTokenAsync("refresh-antigo").Returns(AuthResult());

        // Act
        var result = await CreateController(_presenceService).Refresh();

        // Assert — novo access token no corpo, cookies trocados e acesso registrado sem contar login
        var ok = Assert.IsType<OkObjectResult>(result);
        Assert.Equal("access-token", ok.Value!.GetType().GetProperty("Token")!.GetValue(ok.Value));
        Assert.Contains(SetCookieHeaders(), h => h.StartsWith("mm_access_token=access-token", StringComparison.Ordinal));
        Assert.Contains(SetCookieHeaders(), h => h.StartsWith("mm_refresh_token=refresh-token", StringComparison.Ordinal));
        await _presenceService.Received(1).RecordSessionRefreshAsync(UserId, UserAgent);
        await _presenceService.DidNotReceiveWithAnyArgs().RecordLoginAsync(default!, default);
    }

    [Fact]
    public async Task Refresh_WithoutCookie_ShouldReturn401WithoutRecordingPresence()
    {
        // Act
        var result = await CreateController(_presenceService).Refresh();

        // Assert
        Assert.Equal(StatusCodes.Status401Unauthorized, StatusCode(result));
        await _authService.DidNotReceiveWithAnyArgs().RefreshTokenAsync(default!);
        await _presenceService.DidNotReceiveWithAnyArgs().RecordSessionRefreshAsync(default!, default);
    }

    [Fact]
    public async Task Refresh_WithInvalidExpiredOrDeletedUserToken_ShouldReturn401WithoutRecordingPresence()
    {
        // Arrange
        _httpContext.Request.Headers.Cookie = "mm_refresh_token=refresh-invalido";
        _authService.RefreshTokenAsync("refresh-invalido")
            .ThrowsAsync(new UnauthorizedAccessException("Refresh token inválido ou expirado"));

        // Act
        var result = await CreateController(_presenceService).Refresh();

        // Assert
        Assert.Equal(StatusCodes.Status401Unauthorized, StatusCode(result));
        Assert.Empty(SetCookieHeaders());
        await _presenceService.DidNotReceiveWithAnyArgs().RecordSessionRefreshAsync(default!, default);
    }

    // --- Logout ---

    [Fact]
    public async Task Logout_ShouldRevokeRefreshTokenAccessTokenAndRemoveCookies()
    {
        // Arrange
        AuthenticateRequest();

        // Act
        var result = await CreateController(_presenceService).Logout();

        // Assert
        Assert.IsType<NoContentResult>(result);
        await _authService.Received(1).RevokeRefreshTokenAsync(UserId);
        _blacklist.Received(1).Revoke("jti-atual", Arg.Any<DateTime>());
        Assert.Contains(SetCookieHeaders(), h => h.StartsWith("mm_access_token=;", StringComparison.Ordinal));
        Assert.Contains(SetCookieHeaders(), h => h.StartsWith("mm_refresh_token=;", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Logout_WhenRevokingRefreshTokenFails_ShouldStillEndSessionAndLogWarning()
    {
        // Arrange
        AuthenticateRequest();
        _authService.RevokeRefreshTokenAsync(UserId).ThrowsAsync(new TimeoutException("mongo indisponível"));

        // Act
        var result = await CreateController(_presenceService).Logout();

        // Assert — sessão encerrada mesmo assim e falha registrada, sem a mensagem da exceção
        Assert.IsType<NoContentResult>(result);
        _blacklist.Received(1).Revoke("jti-atual", Arg.Any<DateTime>());
        Assert.Contains(SetCookieHeaders(), h => h.StartsWith("mm_refresh_token=;", StringComparison.Ordinal));
        var warning = Assert.Single(_logger.ReceivedCalls(), c =>
            c.GetMethodInfo().Name == nameof(ILogger.Log) && c.GetArguments()[0] is LogLevel.Warning);
        Assert.DoesNotContain("mongo indisponível", warning.GetArguments()[2]!.ToString());
        Assert.Null(warning.GetArguments()[3]);
    }

    // --- Dados da sessão ---

    [Fact]
    public async Task Me_ShouldReturnConfirmationStateAndCurrentEmailFromTheDatabase()
    {
        // Arrange — e-mail trocado depois do login: o do token está desatualizado
        AuthenticateRequest();
        var deadline = new DateTime(2026, 12, 14, 15, 0, 0, DateTimeKind.Utc);
        SetupUser(new User { Id = UserId, Email = "novo@exemplo.com", EmailConfirmationDeadline = deadline });

        // Act
        var result = await CreateController(_presenceService).Me();

        // Assert
        var ok = Assert.IsType<OkObjectResult>(result);
        Assert.Equal("novo@exemplo.com", Property(ok.Value, "Email"));
        Assert.Equal(false, Property(ok.Value, "EmailConfirmed"));
        Assert.Equal(deadline, Property(ok.Value, "EmailConfirmationDeadline"));
    }

    [Fact]
    public async Task Me_ForExistingUserWithoutDeadline_ShouldReportUnconfirmedWithoutDeadline()
    {
        // Arrange
        AuthenticateRequest();
        SetupUser(new User { Id = UserId, Email = Email });

        // Act
        var ok = Assert.IsType<OkObjectResult>(await CreateController(_presenceService).Me());

        // Assert
        Assert.Equal(false, Property(ok.Value, "EmailConfirmed"));
        Assert.Null(Property(ok.Value, "EmailConfirmationDeadline"));
    }

    [Fact]
    public async Task Me_ForConfirmedUser_ShouldReportConfirmed()
    {
        // Arrange
        AuthenticateRequest();
        SetupUser(new User { Id = UserId, Email = Email, EmailConfirmedAt = DateTime.UtcNow });

        // Act
        var ok = Assert.IsType<OkObjectResult>(await CreateController(_presenceService).Me());

        // Assert
        Assert.Equal(true, Property(ok.Value, "EmailConfirmed"));
    }

    // --- Confirmação de e-mail ---

    [Fact]
    public async Task ConfirmEmail_WithToken_ShouldReturnTheServiceResult()
    {
        // Arrange
        _emailConfirmation.ConfirmAsync("token-claro")
            .Returns(new ConfirmEmailResponseDto { Status = ConfirmEmailStatus.Confirmed });

        // Act
        var result = await CreateController(_presenceService).ConfirmEmail(new ConfirmEmailRequestDto { Token = "token-claro" });

        // Assert
        var ok = Assert.IsType<OkObjectResult>(result);
        Assert.Equal(ConfirmEmailStatus.Confirmed, Assert.IsType<ConfirmEmailResponseDto>(ok.Value).Status);
    }

    [Fact]
    public async Task ConfirmEmail_WithEmptyToken_ShouldReturn400WithoutCallingTheService()
    {
        // Act
        var result = await CreateController(_presenceService).ConfirmEmail(new ConfirmEmailRequestDto { Token = "" });

        // Assert
        Assert.Equal(StatusCodes.Status400BadRequest, StatusCode(result));
        await _emailConfirmation.DidNotReceiveWithAnyArgs().ConfirmAsync(default!);
    }

    [Fact]
    public async Task ConfirmEmail_WhenTokenIsRefused_ShouldLetTheMiddlewareAnswerWithTheCode()
    {
        // Arrange
        _emailConfirmation.ConfirmAsync("token-vencido").ThrowsAsync(UserTokenException.Expired());

        // Act & Assert
        var ex = await Assert.ThrowsAsync<UserTokenException>(() =>
            CreateController(_presenceService).ConfirmEmail(new ConfirmEmailRequestDto { Token = "token-vencido" }));
        Assert.Equal(UserTokenException.ExpiredCode, ex.Code);
    }

    [Fact]
    public void ConfirmEmail_ShouldBeAnonymousWithAuthRateLimit()
    {
        // Act
        var method = typeof(AuthController).GetMethod(nameof(AuthController.ConfirmEmail))!;

        // Assert
        Assert.NotEmpty(method.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AllowAnonymousAttribute), false));
        var rateLimit = Assert.Single(method.GetCustomAttributes(typeof(Microsoft.AspNetCore.RateLimiting.EnableRateLimitingAttribute), false));
        Assert.Equal("auth", ((Microsoft.AspNetCore.RateLimiting.EnableRateLimitingAttribute)rateLimit).PolicyName);
    }

    // --- Reenvio da confirmação ---

    [Fact]
    public async Task ResendConfirmation_ShouldResendForTheSessionUser()
    {
        // Arrange
        AuthenticateRequest();
        _emailConfirmation.ResendAsync(UserId)
            .Returns(new ResendEmailConfirmationResponseDto { Status = ResendEmailConfirmationStatus.Sent });

        // Act
        var result = await CreateController(_presenceService).ResendConfirmation();

        // Assert
        var ok = Assert.IsType<OkObjectResult>(result);
        Assert.Equal(ResendEmailConfirmationStatus.Sent, Assert.IsType<ResendEmailConfirmationResponseDto>(ok.Value).Status);
    }

    [Fact]
    public async Task ResendConfirmation_WithoutUser_ShouldReturn401()
    {
        // Act
        var result = await CreateController(_presenceService).ResendConfirmation();

        // Assert
        Assert.Equal(StatusCodes.Status401Unauthorized, StatusCode(result));
        await _emailConfirmation.DidNotReceiveWithAnyArgs().ResendAsync(default!);
    }

    [Fact]
    public async Task ResendConfirmation_WhenLimitIsReached_ShouldLetTheMiddlewareAnswer429()
    {
        // Arrange
        AuthenticateRequest();
        _emailConfirmation.ResendAsync(UserId).ThrowsAsync(new EmailSendLimitException(TimeSpan.FromMinutes(2)));

        // Act & Assert
        await Assert.ThrowsAsync<EmailSendLimitException>(() => CreateController(_presenceService).ResendConfirmation());
    }

    // --- Recuperação de senha ---

    [Fact]
    public async Task ForgotPassword_WithValidEmail_ShouldReturnTheServiceMessage()
    {
        // Arrange
        _passwordReset.RequestAsync(Email)
            .Returns(new ForgotPasswordResponseDto { Message = PasswordResetService.RequestMessage });

        // Act
        var result = await CreateController(_presenceService).ForgotPassword(new ForgotPasswordRequestDto { Email = Email });

        // Assert
        var ok = Assert.IsType<OkObjectResult>(result);
        Assert.Equal(PasswordResetService.RequestMessage, Assert.IsType<ForgotPasswordResponseDto>(ok.Value).Message);
    }

    [Fact]
    public async Task ForgotPassword_WithInvalidEmail_ShouldReturn400WithoutCallingTheService()
    {
        // Act
        var result = await CreateController(_presenceService).ForgotPassword(new ForgotPasswordRequestDto { Email = "nao-e-email" });

        // Assert
        Assert.Equal(StatusCodes.Status400BadRequest, StatusCode(result));
        await _passwordReset.DidNotReceiveWithAnyArgs().RequestAsync(default!);
    }

    [Fact]
    public async Task ResetPassword_WithTokenAndStrongPassword_ShouldResetAndReturn204()
    {
        // Act
        var result = await CreateController(_presenceService).ResetPassword(
            new ResetPasswordRequestDto { Token = "token-claro", NewPassword = Password });

        // Assert
        Assert.IsType<NoContentResult>(result);
        await _passwordReset.Received(1).ResetAsync("token-claro", Password);
    }

    [Fact]
    public async Task ResetPassword_WithWeakPassword_ShouldReturn400WithoutCallingTheService()
    {
        // Act
        var result = await CreateController(_presenceService).ResetPassword(
            new ResetPasswordRequestDto { Token = "token-claro", NewPassword = "fraca" });

        // Assert
        Assert.Equal(StatusCodes.Status400BadRequest, StatusCode(result));
        await _passwordReset.DidNotReceiveWithAnyArgs().ResetAsync(default!, default!);
    }

    [Fact]
    public async Task ResetPassword_WhenTokenIsRefused_ShouldLetTheMiddlewareAnswerWithTheCode()
    {
        // Arrange
        _passwordReset.ResetAsync("token-usado", Password).ThrowsAsync(UserTokenException.Used());

        // Act & Assert
        var ex = await Assert.ThrowsAsync<UserTokenException>(() =>
            CreateController(_presenceService).ResetPassword(
                new ResetPasswordRequestDto { Token = "token-usado", NewPassword = Password }));
        Assert.Equal(UserTokenException.UsedCode, ex.Code);
    }

    [Theory]
    [InlineData(nameof(AuthController.ForgotPassword))]
    [InlineData(nameof(AuthController.ResetPassword))]
    public void PasswordRecoveryEndpoints_ShouldBeAnonymousWithAuthRateLimit(string methodName)
    {
        // Act
        var method = typeof(AuthController).GetMethod(methodName)!;

        // Assert
        Assert.NotEmpty(method.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AllowAnonymousAttribute), false));
        var rateLimit = Assert.Single(method.GetCustomAttributes(typeof(Microsoft.AspNetCore.RateLimiting.EnableRateLimitingAttribute), false));
        Assert.Equal("auth", ((Microsoft.AspNetCore.RateLimiting.EnableRateLimitingAttribute)rateLimit).PolicyName);
    }

    private void SetupUser(User user)
    {
        var users = Substitute.For<IUserRepository>();
        users.GetByIdAsync(user.Id).Returns(user);
        _unitOfWork.Users.Returns(users);
    }

    private static object? Property(object? value, string name) => value!.GetType().GetProperty(name)!.GetValue(value);

    private void AuthenticateRequest()
    {
        var expiry = DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds().ToString();
        _httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, UserId),
            new Claim(JwtRegisteredClaimNames.Jti, "jti-atual"),
            new Claim("exp", expiry),
        ], "Bearer"));
    }

    private AuthController CreateController(IUserPresenceService presenceService)
        => new(
            _authService,
            new RegisterRequestValidator(),
            new LoginRequestValidator(),
            new ConfirmEmailRequestValidator(),
            _emailConfirmation,
            new ForgotPasswordRequestValidator(),
            new ResetPasswordRequestValidator(),
            _passwordReset,
            _blacklist,
            _unitOfWork,
            presenceService,
            _logger)
        {
            ControllerContext = new ControllerContext { HttpContext = _httpContext }
        };

    private static AuthResponseDto AuthResult() => new()
    {
        Id = UserId,
        Name = "Pessoa",
        Email = Email,
        Token = "access-token",
        RefreshToken = "refresh-token",
    };

    private static LoginRequestDto LoginRequest() => new() { Email = Email, Password = Password };

    private static RegisterRequestDto RegisterRequest() => new() { Name = "Pessoa", Email = Email, Password = Password };

    private static int? StatusCode(IActionResult result) => (result as IStatusCodeActionResult)?.StatusCode;

    private IReadOnlyList<string> SetCookieHeaders()
        => _httpContext.Response.Headers.SetCookie.Select(h => h ?? string.Empty).ToList();
}
