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
using Microsoft.Extensions.Logging.Abstractions;
using MoneyManager.Presentation.Streaming;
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
    private readonly DefaultHttpContext _httpContext = new()
    {
        User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, UserId)], "TestAuth")),
        Response = { Body = new MemoryStream() }
    };

    private string ResponseBody()
    {
        _httpContext.Response.Body.Position = 0;
        return new StreamReader(_httpContext.Response.Body).ReadToEnd();
    }

    private static Task AnyAsk(IAssistantService service, string? conversationId = null)
        => service.AskAsync(UserId, conversationId, Arg.Any<AssistantAskRequestDto>(), Arg.Any<IAssistantEventWriter>(), Arg.Any<CancellationToken>());

    public AssistantControllerTests()
    {
        // Validator real: o controller é quem invoca a validação
        _controller = new AssistantController(
            _service,
            _access,
            new AssistantAskValidator(new AssistantOptions { MaxQuestionLength = 500 }),
            new AssistantConsentValidator(),
            NullLogger<AssistantController>.Instance)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = _httpContext
            }
        };
    }

    [Fact]
    public async Task Ask_WithValidQuestion_ShouldStreamServiceEventsAsSse()
    {
        // Arrange: o serviço abre o stream e envia um trecho e o fim
        _service.AskAsync(UserId, null, Arg.Any<AssistantAskRequestDto>(), Arg.Any<IAssistantEventWriter>(), Arg.Any<CancellationToken>())
            .Returns(async call =>
            {
                var writer = call.Arg<IAssistantEventWriter>();
                await writer.OpenAsync(CancellationToken.None);
                await writer.WriteAsync(new AssistantTextDeltaEvent("R$ 10,00"), CancellationToken.None);
                await writer.WriteAsync(new AssistantDoneEvent("c1", "m1", "Ok", 4, 0.001m), CancellationToken.None);
            });

        // Act
        var result = await _controller.Ask(new AssistantAskRequestDto { Question = "Quanto gastei?" });

        // Assert
        Assert.IsType<EmptyResult>(result);
        Assert.Equal(StatusCodes.Status200OK, _httpContext.Response.StatusCode);
        Assert.Equal(SseAssistantEventWriter.ContentType, _httpContext.Response.ContentType);
        Assert.Equal("no", _httpContext.Response.Headers["X-Accel-Buffering"]);
        Assert.Equal(
            "event: text_delta\ndata: {\"text\":\"R$ 10,00\"}\n\n" +
            "event: done\ndata: {\"conversationId\":\"c1\",\"messageId\":\"m1\",\"status\":\"Ok\",\"remainingQuota\":4,\"costUsd\":0.001}\n\n",
            ResponseBody());
        await _service.Received(1).AskAsync(
            UserId, null, Arg.Is<AssistantAskRequestDto>(r => r.Question == "Quanto gastei?"), Arg.Any<IAssistantEventWriter>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AskInConversation_ShouldPassConversationIdToService()
    {
        // Act
        var result = await _controller.AskInConversation("64b7f0c2a1b2c3d4e5f60718", new AssistantAskRequestDto { Question = "E em novembro?" });

        // Assert
        Assert.IsType<EmptyResult>(result);
        await AnyAsk(_service.Received(1), "64b7f0c2a1b2c3d4e5f60718");
    }

    [Fact]
    public async Task AskInConversation_WhenConversationIsNotFound_ShouldLetMiddlewareReturn404()
    {
        // Arrange
        AnyAsk(_service, "outra").ThrowsAsync(new KeyNotFoundException("Conversa não encontrada."));

        // Act & Assert: o stream não foi aberto, então o middleware ainda define o status
        await Assert.ThrowsAsync<KeyNotFoundException>(() => _controller.AskInConversation("outra", new AssistantAskRequestDto { Question = "oi" }));
        Assert.False(_httpContext.Response.HasStarted);
    }

    [Fact]
    public async Task Ask_WhenFailingAfterStreamOpened_ShouldWriteErrorEventInsteadOfThrowing()
    {
        // Arrange
        AnyAsk(_service).Returns(async call =>
        {
            await call.Arg<IAssistantEventWriter>().OpenAsync(CancellationToken.None);
            throw new InvalidOperationException("falha ao gravar");
        });

        // Act
        var result = await _controller.Ask(new AssistantAskRequestDto { Question = "oi" });

        // Assert
        Assert.IsType<EmptyResult>(result);
        var body = ResponseBody();
        Assert.StartsWith("event: error\n", body);
        Assert.Contains("\"errorCode\":\"internal_error\"", body);
        Assert.DoesNotContain("falha ao gravar", body);
    }

    [Fact]
    public async Task Ask_WhenClientDisconnects_ShouldEndQuietly()
    {
        // Arrange
        using var aborted = new CancellationTokenSource();
        _httpContext.RequestAborted = aborted.Token;
        AnyAsk(_service).Returns(async call =>
        {
            await call.Arg<IAssistantEventWriter>().OpenAsync(CancellationToken.None);
            await aborted.CancelAsync();
            throw new OperationCanceledException(aborted.Token);
        });

        // Act
        var result = await _controller.Ask(new AssistantAskRequestDto { Question = "oi" });

        // Assert
        Assert.IsType<EmptyResult>(result);
        Assert.Equal(string.Empty, ResponseBody());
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
        await _service.DidNotReceiveWithAnyArgs().AskAsync(default!, default, default!, default!, default);
    }

    [Fact]
    public async Task Ask_WithQuestionAboveLimit_ShouldReturnBadRequest()
    {
        // Act
        var result = await _controller.Ask(new AssistantAskRequestDto { Question = new string('a', 501) });

        // Assert
        var badRequest = Assert.IsType<BadRequestObjectResult>(result);
        Assert.Contains("A pergunta deve ter no máximo 500 caracteres.", Assert.IsType<ApiErrorResponse>(badRequest.Value).Errors);
        await _service.DidNotReceiveWithAnyArgs().AskAsync(default!, default, default!, default!, default);
    }

    [Fact]
    public async Task Ask_WithQuestionAtLimit_ShouldCallService()
    {
        // Act
        await _controller.Ask(new AssistantAskRequestDto { Question = new string('a', 500) });

        // Assert
        await _service.ReceivedWithAnyArgs(1).AskAsync(default!, default, default!, default!, default);
    }

    [Fact]
    public async Task Ask_WhenServiceRefusesAccess_ShouldLetMiddlewareMapTheException()
    {
        // Arrange
        AnyAsk(_service).ThrowsAsync(new PremiumRequiredException());

        // Act & Assert
        await Assert.ThrowsAsync<PremiumRequiredException>(() => _controller.Ask(new AssistantAskRequestDto { Question = "oi" }));
    }

    [Theory]
    [InlineData(nameof(AssistantController.Ask))]
    [InlineData(nameof(AssistantController.AskInConversation))]
    public void AskRoutes_ShouldUseAssistantRateLimitPolicy(string action)
    {
        // Act
        var attribute = typeof(AssistantController)
            .GetMethod(action)!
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
        AnyAsk(_service).ThrowsAsync(refusal);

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
