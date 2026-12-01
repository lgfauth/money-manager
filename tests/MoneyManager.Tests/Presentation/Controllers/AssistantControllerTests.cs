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
using MoneyManager.Presentation.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace MoneyManager.Tests.Presentation.Controllers;

public class AssistantControllerTests
{
    private const string UserId = "user-abc";

    private readonly IAssistantService _service = Substitute.For<IAssistantService>();
    private readonly IAssistantAccessService _access = Substitute.For<IAssistantAccessService>();
    private readonly AssistantController _controller;

    public AssistantControllerTests()
    {
        // Validator real: o controller é quem invoca a validação
        _controller = new AssistantController(
            _service,
            _access,
            new AssistantAskValidator(new AssistantOptions { MaxQuestionLength = 500 }),
            new AssistantConsentValidator())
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

    [Fact]
    public void Ask_ShouldUseAssistantRateLimitPolicy()
    {
        // Act
        var attribute = typeof(AssistantController)
            .GetMethod(nameof(AssistantController.Ask))!
            .GetCustomAttributes(typeof(EnableRateLimitingAttribute), inherit: false)
            .Cast<EnableRateLimitingAttribute>()
            .Single();

        // Assert
        Assert.Equal(AssistantRateLimiterPolicy.PolicyName, attribute.PolicyName);
    }

    public static TheoryData<Exception> AccessDeniedExceptions => new()
    {
        new AssistantQuotaExceededException(5, DateTime.UtcNow, "Cota esgotada"),
        new AssistantConsentRequiredException(),
        new AssistantCostCapReachedException(),
        new AssistantQuestionInProgressException()
    };

    [Theory]
    [MemberData(nameof(AccessDeniedExceptions))]
    public async Task Ask_WhenAccessLimitRefuses_ShouldLetMiddlewareMapTheException(Exception refusal)
    {
        // Arrange
        _service.AskAsync(UserId, null, Arg.Any<AssistantAskRequestDto>(), Arg.Any<CancellationToken>()).ThrowsAsync(refusal);

        // Act & Assert
        var thrown = await Assert.ThrowsAnyAsync<Exception>(() => _controller.Ask(new AssistantAskRequestDto { Question = "oi" }));
        Assert.Same(refusal, thrown);
    }

    // --- Cota e consentimento ---

    [Fact]
    public async Task GetQuota_ShouldReturnStatusOfAuthenticatedUser()
    {
        // Arrange
        var status = new AssistantQuotaResponseDto { DailyQuota = 5, Used = 2, Remaining = 3, IsAvailable = true };
        _access.GetStatusAsync(UserId).Returns(status);

        // Act
        var result = await _controller.GetQuota();

        // Assert
        var ok = Assert.IsType<OkObjectResult>(result);
        Assert.Same(status, ok.Value);
    }

    [Fact]
    public async Task GetQuota_WithoutPremium_ShouldLetMiddlewareMapTheException()
    {
        // Arrange
        _access.GetStatusAsync(UserId).ThrowsAsync(new PremiumRequiredException());

        // Act & Assert
        await Assert.ThrowsAsync<PremiumRequiredException>(() => _controller.GetQuota());
    }

    [Fact]
    public async Task AcceptConsent_WithVersion_ShouldRegisterForAuthenticatedUser()
    {
        // Arrange
        var status = new AssistantQuotaResponseDto { ConsentAccepted = true, ConsentVersion = "2026-12" };
        _access.AcceptConsentAsync(UserId, Arg.Any<AssistantConsentRequestDto>()).Returns(status);

        // Act
        var result = await _controller.AcceptConsent(new AssistantConsentRequestDto { Version = "2026-12" });

        // Assert
        var ok = Assert.IsType<OkObjectResult>(result);
        Assert.Same(status, ok.Value);
        await _access.Received(1).AcceptConsentAsync(UserId, Arg.Is<AssistantConsentRequestDto>(r => r.Version == "2026-12"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public async Task AcceptConsent_WithoutVersion_ShouldReturnBadRequestWithoutCallingService(string? version)
    {
        // Act
        var result = await _controller.AcceptConsent(version is null ? null : new AssistantConsentRequestDto { Version = version });

        // Assert
        var badRequest = Assert.IsType<BadRequestObjectResult>(result);
        Assert.Contains("Informe a versão do termo aceito.", Assert.IsType<ApiErrorResponse>(badRequest.Value).Errors);
        await _access.DidNotReceiveWithAnyArgs().AcceptConsentAsync(default!, default!);
    }

    [Fact]
    public async Task AcceptConsent_WithVersionAboveLimit_ShouldReturnBadRequest()
    {
        // Act
        var result = await _controller.AcceptConsent(new AssistantConsentRequestDto { Version = new string('v', 51) });

        // Assert
        Assert.IsType<BadRequestObjectResult>(result);
        await _access.DidNotReceiveWithAnyArgs().AcceptConsentAsync(default!, default!);
    }
}
