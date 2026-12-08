using Microsoft.AspNetCore.Http;
using MoneyManager.Presentation.Middlewares;
using Xunit;

namespace MoneyManager.Tests.Presentation.Middlewares;

public class RequestLoggingMiddlewareTests
{
    [Fact]
    public void SanitizeQueryString_ShouldMaskTokenAndKeepOtherParameters()
    {
        // Act
        var result = RequestLoggingMiddleware.SanitizeQueryString(new QueryString("?token=segredo-do-link&page=2"));

        // Assert
        Assert.NotNull(result);
        Assert.DoesNotContain("segredo-do-link", result);
        Assert.Contains("token=***", Uri.UnescapeDataString(result!));
        Assert.Contains("page=2", result);
    }

    [Fact]
    public void SanitizeQueryString_ShouldMaskTokenRegardlessOfCase()
    {
        var result = RequestLoggingMiddleware.SanitizeQueryString(new QueryString("?Token=segredo"));

        Assert.DoesNotContain("segredo", result);
    }

    [Fact]
    public void SanitizeQueryString_WithoutQuery_ShouldReturnNull()
    {
        Assert.Null(RequestLoggingMiddleware.SanitizeQueryString(QueryString.Empty));
    }

    [Fact]
    public void SanitizeQueryString_WithoutSensitiveKeys_ShouldKeepValues()
    {
        var result = RequestLoggingMiddleware.SanitizeQueryString(new QueryString("?startDate=2026-01-01&type=Expense"));

        Assert.Equal("?startDate=2026-01-01&type=Expense", result);
    }
}
