using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using MoneyManager.Domain.Exceptions;
using MoneyManager.Presentation.Middlewares;
using NSubstitute;
using Xunit;

namespace MoneyManager.Tests.Presentation.Middlewares;

public class ExceptionHandlingMiddlewareTests
{
    private static async Task<(int Status, string Message)> RunAsync(Exception exception)
    {
        var environment = Substitute.For<IHostEnvironment>();
        environment.EnvironmentName.Returns("Production");
        var middleware = new ExceptionHandlingMiddleware(
            _ => throw exception, NullLogger<ExceptionHandlingMiddleware>.Instance, environment);
        var context = new DefaultHttpContext();
        context.Response.Body = new MemoryStream();

        await middleware.InvokeAsync(context);

        context.Response.Body.Position = 0;
        using var document = await JsonDocument.ParseAsync(context.Response.Body);
        return (context.Response.StatusCode, document.RootElement.GetProperty("message").GetString()!);
    }

    [Fact]
    public async Task InvokeAsync_WithAssistantUnavailable_ShouldReturn503WithMessage()
    {
        // Act
        var (status, message) = await RunAsync(new AssistantUnavailableException());

        // Assert
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, status);
        Assert.Equal(AssistantUnavailableException.DefaultMessage, message);
    }

    [Fact]
    public async Task InvokeAsync_WithPremiumRequired_ShouldReturn403()
    {
        // Act
        var (status, _) = await RunAsync(new PremiumRequiredException());

        // Assert
        Assert.Equal(StatusCodes.Status403Forbidden, status);
    }

    [Fact]
    public async Task InvokeAsync_WithAssistantQuotaExceeded_ShouldReturn429WithRenewalMessage()
    {
        // Act
        var (status, message) = await RunAsync(new AssistantQuotaExceededException(
            5, new DateTime(2026, 12, 2, 3, 0, 0, DateTimeKind.Utc), "A cota renova em 02/12/2026 às 00h00 (horário de Brasília)."));

        // Assert
        Assert.Equal(StatusCodes.Status429TooManyRequests, status);
        Assert.Contains("02/12/2026 às 00h00", message);
    }

    [Fact]
    public async Task InvokeAsync_WithAssistantQuestionInProgress_ShouldReturn409()
    {
        // Act
        var (status, message) = await RunAsync(new AssistantQuestionInProgressException());

        // Assert
        Assert.Equal(StatusCodes.Status409Conflict, status);
        Assert.Equal(AssistantQuestionInProgressException.DefaultMessage, message);
    }

    [Fact]
    public async Task InvokeAsync_WithAssistantActionConflict_ShouldReturn409WithOwnMessage()
    {
        // Act
        var (status, message) = await RunAsync(new AssistantActionConflictException("Esta proposta expirou."));

        // Assert
        Assert.Equal(StatusCodes.Status409Conflict, status);
        Assert.Equal("Esta proposta expirou.", message);
    }

    [Fact]
    public async Task InvokeAsync_WithAssistantConsentRequired_ShouldReturn428DistinctFromPremium()
    {
        // Act
        var (status, message) = await RunAsync(new AssistantConsentRequiredException());

        // Assert
        Assert.Equal(StatusCodes.Status428PreconditionRequired, status);
        Assert.Equal(AssistantConsentRequiredException.DefaultMessage, message);
    }

    [Fact]
    public async Task InvokeAsync_WithAssistantCostCapReached_ShouldReturn503WithOwnMessage()
    {
        // Act
        var (status, message) = await RunAsync(new AssistantCostCapReachedException());

        // Assert
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, status);
        Assert.Equal(AssistantCostCapReachedException.DefaultMessage, message);
        Assert.NotEqual(AssistantUnavailableException.DefaultMessage, message);
    }

    [Fact]
    public async Task InvokeAsync_WithStatementImportConflict_ShouldReturn409()
    {
        // Act
        var (status, _) = await RunAsync(new StatementImportConflictException("Conta sincronizada."));

        // Assert
        Assert.Equal(StatusCodes.Status409Conflict, status);
    }

    [Fact]
    public async Task InvokeAsync_WithStatementImportValidation_ShouldReturn400()
    {
        // Act
        var (status, _) = await RunAsync(new StatementImportValidationException("Conta não aceita extrato."));

        // Assert
        Assert.Equal(StatusCodes.Status400BadRequest, status);
    }
}
