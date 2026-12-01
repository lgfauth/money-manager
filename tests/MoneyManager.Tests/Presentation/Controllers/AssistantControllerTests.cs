using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.DTOs.Response;
using MoneyManager.Application.Services.Assistant;
using MoneyManager.Application.Validators;
using MoneyManager.Domain.Exceptions;
using MoneyManager.Presentation.Controllers;
using MoneyManager.Presentation.Models;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace MoneyManager.Tests.Presentation.Controllers;

public class AssistantControllerTests
{
    private const string UserId = "user-abc";

    private readonly IAssistantService _service = Substitute.For<IAssistantService>();
    private readonly AssistantController _controller;

    public AssistantControllerTests()
    {
        // Validator real: o controller é quem invoca a validação
        _controller = new AssistantController(_service, new AssistantAskValidator(new AssistantOptions { MaxQuestionLength = 500 }))
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(
                        [new Claim(ClaimTypes.NameIdentifier, UserId)], "TestAuth"))
                }
            }
        };
    }

    [Fact]
    public async Task Ask_WithValidQuestion_ShouldReturnAnswerForAuthenticatedUser()
    {
        // Arrange
        var answer = new AssistantAnswerResponseDto { ConversationId = "c1", MessageId = "m1", Status = "Ok", Content = "R$ 10,00" };
        _service.AskAsync(UserId, null, Arg.Any<AssistantAskRequestDto>(), Arg.Any<CancellationToken>()).Returns(answer);

        // Act
        var result = await _controller.Ask(new AssistantAskRequestDto { Question = "Quanto gastei?" });

        // Assert
        var ok = Assert.IsType<OkObjectResult>(result);
        Assert.Same(answer, ok.Value);
        await _service.Received(1).AskAsync(
            UserId, null, Arg.Is<AssistantAskRequestDto>(r => r.Question == "Quanto gastei?"), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Ask_WithEmptyQuestion_ShouldReturnBadRequestWithoutCallingService(string? question)
    {
        // Act
        var result = await _controller.Ask(question is null ? null : new AssistantAskRequestDto { Question = question });

        // Assert
        var badRequest = Assert.IsType<BadRequestObjectResult>(result);
        Assert.Contains("Escreva uma pergunta.", Assert.IsType<ApiErrorResponse>(badRequest.Value).Errors);
        await _service.DidNotReceiveWithAnyArgs().AskAsync(default!, default, default!, default);
    }

    [Fact]
    public async Task Ask_WithQuestionAboveLimit_ShouldReturnBadRequest()
    {
        // Act
        var result = await _controller.Ask(new AssistantAskRequestDto { Question = new string('a', 501) });

        // Assert
        var badRequest = Assert.IsType<BadRequestObjectResult>(result);
        Assert.Contains("A pergunta deve ter no máximo 500 caracteres.", Assert.IsType<ApiErrorResponse>(badRequest.Value).Errors);
        await _service.DidNotReceiveWithAnyArgs().AskAsync(default!, default, default!, default);
    }

    [Fact]
    public async Task Ask_WithQuestionAtLimit_ShouldCallService()
    {
        // Act
        await _controller.Ask(new AssistantAskRequestDto { Question = new string('a', 500) });

        // Assert
        await _service.ReceivedWithAnyArgs(1).AskAsync(default!, default, default!, default);
    }

    [Fact]
    public async Task Ask_WhenServiceRefusesAccess_ShouldLetMiddlewareMapTheException()
    {
        // Arrange
        _service.AskAsync(UserId, null, Arg.Any<AssistantAskRequestDto>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new PremiumRequiredException());

        // Act & Assert
        await Assert.ThrowsAsync<PremiumRequiredException>(() => _controller.Ask(new AssistantAskRequestDto { Question = "oi" }));
    }
}
