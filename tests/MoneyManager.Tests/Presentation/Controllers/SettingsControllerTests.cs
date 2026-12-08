using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.DTOs.Response;
using MoneyManager.Application.Services;
using MoneyManager.Application.Validators;
using MoneyManager.Presentation.Controllers;
using NSubstitute;
using Xunit;

namespace MoneyManager.Tests.Presentation.Controllers;

public class SettingsControllerTests
{
    private const string UserId = "user-123";

    private readonly IUserSettingsService _settingsService = Substitute.For<IUserSettingsService>();
    private readonly SettingsController _controller;

    public SettingsControllerTests()
    {
        _controller = new SettingsController(_settingsService, new UpdateInactivityRemindersRequestValidator())
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(
                        new[] { new Claim(ClaimTypes.NameIdentifier, UserId) },
                        "TestAuth"))
                }
            }
        };
    }

    [Fact]
    public async Task UpdateInactivityReminders_WithValue_ShouldCallServiceForTheUser()
    {
        // Arrange
        var expected = new InactivityRemindersResponseDto { Enabled = false, DisabledAt = DateTime.UtcNow };
        _settingsService.SetInactivityRemindersAsync(UserId, false).Returns(expected);

        // Act
        var result = await _controller.UpdateInactivityReminders(new UpdateInactivityRemindersRequestDto { Enabled = false });

        // Assert
        var ok = Assert.IsType<OkObjectResult>(result);
        Assert.Same(expected, ok.Value);
        await _settingsService.Received(1).SetInactivityRemindersAsync(UserId, false);
    }

    [Fact]
    public async Task UpdateInactivityReminders_WithoutValue_ShouldReturnBadRequest()
    {
        // Act
        var result = await _controller.UpdateInactivityReminders(new UpdateInactivityRemindersRequestDto());

        // Assert
        Assert.IsType<BadRequestObjectResult>(result);
        await _settingsService.DidNotReceive().SetInactivityRemindersAsync(Arg.Any<string>(), Arg.Any<bool>());
    }
}
