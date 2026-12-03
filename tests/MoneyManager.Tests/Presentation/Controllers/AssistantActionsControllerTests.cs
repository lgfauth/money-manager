using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.DTOs.Response;
using MoneyManager.Application.Services.Assistant;
using MoneyManager.Application.Validators;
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
        _controller = new AssistantActionsController(_service, new ConfirmAssistantActionRequestValidator())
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
    public async Task Confirm_WithSelection_ShouldPassSelectedTransactionsToService()
    {
        // Arrange
        var request = new ConfirmAssistantActionRequestDto { TransactionIds = ["64b7f0c2a1b2c3d4e5f60720", "64b7f0c2a1b2c3d4e5f60721"] };
        var card = new AssistantPendingActionResponseDto { Id = ActionId, Status = "Confirmed" };
        _service.ConfirmAsync(UserId, ActionId, Arg.Any<IReadOnlyCollection<string>?>()).Returns(card);

        // Act
        var result = await _controller.Confirm(ActionId, request);

        // Assert
        Assert.Same(card, Assert.IsType<OkObjectResult>(result).Value);
        await _service.Received(1).ConfirmAsync(UserId, ActionId, Arg.Is<IReadOnlyCollection<string>?>(ids =>
            ids != null && ids.SequenceEqual(request.TransactionIds!)));
    }

    [Fact]
    public async Task Confirm_WithoutBody_ShouldConfirmEverything()
    {
        // Act
        await _controller.Confirm(ActionId, null);

        // Assert
        await _service.Received(1).ConfirmAsync(UserId, ActionId, null);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("abc")]
    public async Task Confirm_WithInvalidSelection_ShouldReturnBadRequestWithoutCallingService(string? id)
    {
        // Arrange: lista vazia ou id malformado
        List<string> ids = id is null ? [] : [id];

        // Act
        var result = await _controller.Confirm(ActionId, new ConfirmAssistantActionRequestDto { TransactionIds = ids });

        // Assert
        Assert.IsType<BadRequestObjectResult>(result);
        await _service.DidNotReceiveWithAnyArgs().ConfirmAsync(default!, default!, default);
    }

    [Fact]
    public async Task Confirm_WithIdOutsideBatch_ShouldLetMiddlewareAnswerBadRequest()
    {
        // Arrange: o ExceptionHandlingMiddleware responde 400 para InvalidOperationException
        _service.ConfirmAsync(UserId, ActionId, Arg.Any<IReadOnlyCollection<string>?>())
            .ThrowsAsync(new InvalidOperationException(AssistantActionService.ItemNotInBatchMessage));

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(() => _controller.Confirm(
            ActionId, new ConfirmAssistantActionRequestDto { TransactionIds = ["64b7f0c2a1b2c3d4e5f60722"] }));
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
