using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.DTOs.Response;
using MoneyManager.Application.Services;
using MoneyManager.Application.Services.Email;
using MoneyManager.Application.Validators;
using MoneyManager.Domain.Exceptions;
using MoneyManager.Presentation.Controllers;
using MoneyManager.Presentation.RateLimiting;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace MoneyManager.Tests.Presentation.Controllers;

public class EmailPreferencesControllerTests
{
    private const string RawToken = "token-claro-de-desativacao";

    private readonly IInactivityReminderOptOutService _optOutService = Substitute.For<IInactivityReminderOptOutService>();
    private readonly EmailPreferencesController _controller;

    public EmailPreferencesControllerTests()
    {
        _controller = new EmailPreferencesController(
            _optOutService,
            new InactivityReminderOptOutRequestValidator(),
            new EmailOptions { WebBaseUrl = "https://moneymanager.com.br" })
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
    }

    [Fact]
    public void Controller_ShouldBePublicWithOwnRateLimit()
    {
        var type = typeof(EmailPreferencesController);
        Assert.NotNull(type.GetCustomAttributes(typeof(AllowAnonymousAttribute), true).SingleOrDefault());
        var rateLimit = Assert.IsType<EnableRateLimitingAttribute>(
            type.GetCustomAttributes(typeof(EnableRateLimitingAttribute), true).Single());
        Assert.Equal(EmailPreferencesRateLimiterPolicy.PolicyName, rateLimit.PolicyName);
    }

    [Fact]
    public async Task OptOut_WithValidToken_ShouldReturnTheDisabledPreference()
    {
        // Arrange
        var expected = new InactivityRemindersResponseDto { Enabled = false, DisabledAt = DateTime.UtcNow };
        _optOutService.OptOutByTokenAsync(RawToken).Returns(expected);

        // Act
        var result = await _controller.OptOut(new InactivityReminderOptOutRequestDto { Token = RawToken });

        // Assert
        var ok = Assert.IsType<OkObjectResult>(result);
        Assert.Same(expected, ok.Value);
    }

    [Fact]
    public async Task OptOut_WithoutToken_ShouldReturnBadRequestWithoutCallingTheService()
    {
        // Act
        var result = await _controller.OptOut(new InactivityReminderOptOutRequestDto());

        // Assert
        Assert.IsType<BadRequestObjectResult>(result);
        await _optOutService.DidNotReceive().OptOutByTokenAsync(Arg.Any<string>());
    }

    [Fact]
    public async Task OptOut_WithExpiredToken_ShouldLetTheExceptionReachTheMiddleware()
    {
        // Arrange — o ExceptionHandlingMiddleware responde 400 com o código token_expired
        _optOutService.OptOutByTokenAsync(RawToken).Throws(UserTokenException.Expired());

        // Act & Assert
        var ex = await Assert.ThrowsAsync<UserTokenException>(() =>
            _controller.OptOut(new InactivityReminderOptOutRequestDto { Token = RawToken }));
        Assert.Equal(UserTokenException.ExpiredCode, ex.Code);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OneClick_ShouldAlwaysReturnOkWithoutBody(bool optedOut)
    {
        // Arrange
        _optOutService.TryOptOutByTokenAsync(RawToken).Returns(optedOut);

        // Act
        var result = await _controller.OneClick(RawToken);

        // Assert — não revela se o token existe
        Assert.IsType<OkResult>(result);
        await _optOutService.Received(1).TryOptOutByTokenAsync(RawToken);
    }

    [Fact]
    public async Task OneClick_WithoutToken_ShouldReturnOk()
    {
        _optOutService.TryOptOutByTokenAsync(null).Returns(false);

        Assert.IsType<OkResult>(await _controller.OneClick(null));
    }

    [Fact]
    public async Task OneClickPage_ShouldRedirectToTheWebPageWithoutDisabling()
    {
        // Act
        var result = _controller.OneClickPage("abc");

        // Assert — o GET não altera nada; só a página do Web desativa
        var redirect = Assert.IsType<RedirectResult>(result);
        Assert.Equal("https://moneymanager.com.br/email-preferences/opt-out?token=abc", redirect.Url);
        await _optOutService.DidNotReceive().TryOptOutByTokenAsync(Arg.Any<string?>());
        await _optOutService.DidNotReceive().OptOutByTokenAsync(Arg.Any<string>());
    }

    [Fact]
    public void OneClickRoute_ShouldMatchTheLinkOfTheListUnsubscribeHeader()
    {
        // Arrange — o cabeçalho do lembrete é montado com InactivityReminderOptOutService.OneClickPath
        var controllerRoute = typeof(EmailPreferencesController)
            .GetCustomAttributes(typeof(RouteAttribute), false).Cast<RouteAttribute>().Single().Template;
        var actionRoute = typeof(EmailPreferencesController).GetMethod(nameof(EmailPreferencesController.OneClick))!
            .GetCustomAttributes(typeof(HttpPostAttribute), false).Cast<HttpPostAttribute>().Single().Template;

        // Assert
        Assert.Equal(InactivityReminderOptOutService.OneClickPath, $"/{controllerRoute}/{actionRoute}");
    }
}
