using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using MoneyManager.Application.DTOs.Response;
using MoneyManager.Application.Services.Assistant;
using MoneyManager.Domain.Exceptions;
using MoneyManager.Presentation.Controllers;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace MoneyManager.Tests.Presentation.Controllers;

public class AssistantActionsControllerTests
{
    private const string UserId = "user-abc";
    private const string ActionId = "64b7f0c2a1b2c3d4e5f60718";

    private readonly IAssistantActionService _service = Substitute.For<IAssistantActionService>();
    private readonly AssistantActionsController _controller;

    public AssistantActionsControllerTests()
    {
        _controller = new AssistantActionsController(_service)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, UserId)], "TestAuth"))
                }
            }
        };
    }

    [Fact]
    public async Task Confirm_ShouldConfirmForAuthenticatedUserAndReturnCard()
    {
        // Arrange
        var card = new AssistantPendingActionResponseDto { Id = ActionId, Status = "Confirmed" };
        _service.ConfirmAsync(UserId, ActionId).Returns(card);

        // Act
        var result = await _controller.Confirm(ActionId);

        // Assert
        Assert.Same(card, Assert.IsType<OkObjectResult>(result).Value);
    }

    [Fact]
    public async Task Cancel_ShouldCancelForAuthenticatedUserAndReturnCard()
    {
        // Arrange
        var card = new AssistantPendingActionResponseDto { Id = ActionId, Status = "Cancelled" };
        _service.CancelAsync(UserId, ActionId).Returns(card);

        // Act
        var result = await _controller.Cancel(ActionId);

        // Assert
        Assert.Same(card, Assert.IsType<OkObjectResult>(result).Value);
    }

    [Fact]
    public async Task Confirm_WhenServiceRefuses_ShouldLetMiddlewareMapStatus()
    {
        // Arrange: 404 e 409 são respondidos pelo ExceptionHandlingMiddleware
        _service.ConfirmAsync(UserId, ActionId).ThrowsAsync(new AssistantActionConflictException("Esta proposta expirou."));
        _service.CancelAsync(UserId, ActionId).ThrowsAsync(new KeyNotFoundException("Proposta não encontrada."));

        // Act & Assert
        await Assert.ThrowsAsync<AssistantActionConflictException>(() => _controller.Confirm(ActionId));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => _controller.Cancel(ActionId));
    }
}
