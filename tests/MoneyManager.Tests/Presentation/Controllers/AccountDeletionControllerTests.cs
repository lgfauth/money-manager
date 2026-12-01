using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.Services;
using MoneyManager.Presentation.Controllers;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace MoneyManager.Tests.Presentation.Controllers;

public class AccountDeletionControllerTests
{
    private const string UserId = "user-123";
    private const string Jti = "jti-abc";
    private const string Password = "senha123";
    private const string Confirmation = "DELETAR MINHA CONTA";
    private static readonly DateTimeOffset TokenExpiry = new(2026, 12, 1, 15, 0, 0, TimeSpan.Zero);

    private readonly IAccountDeletionService _deletionService = Substitute.For<IAccountDeletionService>();
    private readonly ITokenBlacklistService _blacklist = Substitute.For<ITokenBlacklistService>();
    private readonly AccountDeletionController _controller;
    private readonly DefaultHttpContext _httpContext;

    public AccountDeletionControllerTests()
    {
        _httpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(
                new[]
                {
                    new Claim(ClaimTypes.NameIdentifier, UserId),
                    new Claim(JwtRegisteredClaimNames.Jti, Jti),
                    new Claim("exp", TokenExpiry.ToUnixTimeSeconds().ToString()),
                },
                "TestAuth"))
        };

        _controller = new AccountDeletionController(_deletionService, _blacklist)
        {
            ControllerContext = new ControllerContext { HttpContext = _httpContext }
        };
    }

    [Fact]
    public async Task DeleteAccount_WhenSuccessful_ShouldRevokeTokenAndExpireAuthCookies()
    {
        // Arrange
        _deletionService.DeleteUserAccountAsync(UserId, Password).Returns(true);

        // Act
        var result = await _controller.DeleteAccount(Request(Confirmation));

        // Assert — corpo atual mantido
        var ok = Assert.IsType<OkObjectResult>(result);
        using var body = JsonDocument.Parse(JsonSerializer.Serialize(ok.Value));
        Assert.Equal("Conta deletada com sucesso", body.RootElement.GetProperty("message").GetString());
        Assert.True(body.RootElement.GetProperty("deleted").GetBoolean());

        // Token revogado até a expiração e cookies removidos, como no logout
        _blacklist.Received(1).Revoke(Jti, TokenExpiry.UtcDateTime);
        var setCookies = SetCookieHeaders();
        AssertCookieExpired(setCookies, "mm_access_token");
        AssertCookieExpired(setCookies, "mm_refresh_token");
    }

    [Fact]
    public async Task DeleteAccount_WithWrongConfirmationText_ShouldNotDeleteRevokeOrRemoveCookies()
    {
        // Act
        var result = await _controller.DeleteAccount(Request("deletar"));

        // Assert
        Assert.IsType<BadRequestObjectResult>(result);
        await _deletionService.DidNotReceiveWithAnyArgs().DeleteUserAccountAsync(default!, default!);
        _blacklist.DidNotReceiveWithAnyArgs().Revoke(default!, default);
        Assert.Empty(SetCookieHeaders());
    }

    [Fact]
    public async Task DeleteAccount_WithWrongPassword_ShouldNotRevokeOrRemoveCookies()
    {
        // Arrange — senha incorreta: o middleware converte a exceção em 401, como hoje
        _deletionService.DeleteUserAccountAsync(UserId, Password)
            .ThrowsAsync(new UnauthorizedAccessException("Senha incorreta"));

        // Act & Assert
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _controller.DeleteAccount(Request(Confirmation)));
        _blacklist.DidNotReceiveWithAnyArgs().Revoke(default!, default);
        Assert.Empty(SetCookieHeaders());
    }

    [Fact]
    public async Task DeleteAccount_WhenServiceFails_ShouldNotRevokeOrRemoveCookies()
    {
        // Arrange
        _deletionService.DeleteUserAccountAsync(UserId, Password)
            .ThrowsAsync(new Exception("Erro ao deletar conta. Por favor, tente novamente."));

        // Act & Assert
        await Assert.ThrowsAsync<Exception>(() => _controller.DeleteAccount(Request(Confirmation)));
        _blacklist.DidNotReceiveWithAnyArgs().Revoke(default!, default);
        Assert.Empty(SetCookieHeaders());
    }

    [Fact]
    public async Task DeleteAccount_WhenServiceReturnsFalse_ShouldNotRevokeOrRemoveCookies()
    {
        // Arrange
        _deletionService.DeleteUserAccountAsync(UserId, Password).Returns(false);

        // Act
        var result = await _controller.DeleteAccount(Request(Confirmation));

        // Assert
        Assert.IsType<BadRequestObjectResult>(result);
        _blacklist.DidNotReceiveWithAnyArgs().Revoke(default!, default);
        Assert.Empty(SetCookieHeaders());
    }

    [Fact]
    public async Task DeleteAccount_WhenTokenHasNoJti_ShouldStillRemoveCookies()
    {
        // Arrange — sessão sem jti (não deveria ocorrer com tokens emitidos pela API)
        _httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(
            new[] { new Claim(ClaimTypes.NameIdentifier, UserId) }, "TestAuth"));
        _deletionService.DeleteUserAccountAsync(UserId, Password).Returns(true);

        // Act
        var result = await _controller.DeleteAccount(Request(Confirmation));

        // Assert
        Assert.IsType<OkObjectResult>(result);
        _blacklist.DidNotReceiveWithAnyArgs().Revoke(default!, default);
        var setCookies = SetCookieHeaders();
        AssertCookieExpired(setCookies, "mm_access_token");
        AssertCookieExpired(setCookies, "mm_refresh_token");
    }

    private static DeleteAccountRequestDto Request(string confirmation)
        => new() { Password = Password, ConfirmationText = confirmation };

    private string[] SetCookieHeaders()
        => _httpContext.Response.Headers.SetCookie.Select(v => v!).ToArray();

    private static void AssertCookieExpired(string[] setCookies, string cookieName)
    {
        var header = Assert.Single(setCookies, c => c.StartsWith($"{cookieName}=", StringComparison.Ordinal));
        Assert.StartsWith($"{cookieName}=;", header);
        Assert.Contains("expires=Thu, 01 Jan 1970", header, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", header, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=none", header, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", header, StringComparison.OrdinalIgnoreCase);
    }
}
