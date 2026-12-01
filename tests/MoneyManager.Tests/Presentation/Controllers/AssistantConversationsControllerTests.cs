using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.DTOs.Response;
using MoneyManager.Application.Services.Assistant;
using MoneyManager.Application.Validators;
using MoneyManager.Presentation.Controllers;
using MoneyManager.Presentation.Models;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace MoneyManager.Tests.Presentation.Controllers;

public class AssistantConversationsControllerTests
{
    private const string UserId = "user-abc";
    private const string ConversationId = "64b7f0c2a1b2c3d4e5f60718";

    private readonly IAssistantConversationService _service = Substitute.For<IAssistantConversationService>();
    private readonly AssistantConversationsController _controller;

    public AssistantConversationsControllerTests()
    {
        // Validators reais: o controller é quem invoca a validação
        _controller = new AssistantConversationsController(
            _service,
            new AssistantConversationListValidator(),
            new AssistantConversationRenameValidator(),
            new AssistantFeedbackValidator())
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
    public async Task GetConversations_ShouldReturnPageForAuthenticatedUser()
    {
        // Arrange
        var page = new PagedResultDto<AssistantConversationResponseDto> { Page = 2, PageSize = 10 };
        _service.GetConversationsAsync(UserId, 2, 10).Returns(page);

        // Act
        var result = await _controller.GetConversations(new AssistantConversationListRequestDto { Page = 2, PageSize = 10 });

        // Assert
        Assert.Same(page, Assert.IsType<OkObjectResult>(result).Value);
    }

    [Fact]
    public async Task GetConversations_WithPageSizeAboveLimit_ShouldReturnBadRequest()
    {
        // Act
        var result = await _controller.GetConversations(new AssistantConversationListRequestDto { Page = 1, PageSize = 100 });

        // Assert
        Assert.IsType<BadRequestObjectResult>(result);
        await _service.DidNotReceiveWithAnyArgs().GetConversationsAsync(default!, default, default);
    }

    [Fact]
    public async Task GetMessages_ShouldReturnHistory()
    {
        // Arrange
        var history = new AssistantConversationHistoryResponseDto();
        _service.GetMessagesAsync(UserId, ConversationId).Returns(history);

        // Act
        var result = await _controller.GetMessages(ConversationId);

        // Assert
        Assert.Same(history, Assert.IsType<OkObjectResult>(result).Value);
    }

    [Fact]
    public async Task GetMessages_WhenNotFound_ShouldLetMiddlewareReturn404()
    {
        // Arrange
        _service.GetMessagesAsync(UserId, ConversationId).ThrowsAsync(new KeyNotFoundException("Conversa não encontrada."));

        // Act & Assert
        await Assert.ThrowsAsync<KeyNotFoundException>(() => _controller.GetMessages(ConversationId));
    }

    [Fact]
    public async Task Rename_WithValidTitle_ShouldReturnConversation()
    {
        // Arrange
        var renamed = new AssistantConversationResponseDto { Id = ConversationId, Title = "Novo" };
        _service.RenameAsync(UserId, ConversationId, "Novo").Returns(renamed);

        // Act
        var result = await _controller.Rename(ConversationId, new AssistantConversationRenameRequestDto { Title = "Novo" });

        // Assert
        Assert.Same(renamed, Assert.IsType<OkObjectResult>(result).Value);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task Rename_WithoutTitle_ShouldReturnBadRequestWithoutCallingService(string? title)
    {
        // Act
        var result = await _controller.Rename(ConversationId, title is null ? null : new AssistantConversationRenameRequestDto { Title = title });

        // Assert
        var badRequest = Assert.IsType<BadRequestObjectResult>(result);
        Assert.Contains("Informe o título da conversa.", Assert.IsType<ApiErrorResponse>(badRequest.Value).Errors);
        await _service.DidNotReceiveWithAnyArgs().RenameAsync(default!, default!, default!);
    }

    [Fact]
    public async Task Delete_ShouldReturnNoContent()
    {
        // Act
        var result = await _controller.Delete(ConversationId);

        // Assert
        Assert.IsType<NoContentResult>(result);
        await _service.Received(1).DeleteAsync(UserId, ConversationId);
    }

    [Fact]
    public async Task SetFeedback_WithValidRating_ShouldReturnFeedback()
    {
        // Arrange
        var feedback = new AssistantFeedbackResponseDto { MessageId = "m1", Rating = "down", Reason = "slow" };
        _service.SetFeedbackAsync(UserId, "m1", Arg.Any<AssistantFeedbackRequestDto>()).Returns(feedback);

        // Act
        var result = await _controller.SetFeedback("m1", new AssistantFeedbackRequestDto { Rating = "down", Reason = "slow" });

        // Assert
        Assert.Same(feedback, Assert.IsType<OkObjectResult>(result).Value);
    }

    [Fact]
    public async Task SetFeedback_WithInvalidReason_ShouldReturnBadRequest()
    {
        // Act
        var result = await _controller.SetFeedback("m1", new AssistantFeedbackRequestDto { Rating = "down", Reason = "feio" });

        // Assert
        Assert.IsType<BadRequestObjectResult>(result);
        await _service.DidNotReceiveWithAnyArgs().SetFeedbackAsync(default!, default!, default!);
    }
}
