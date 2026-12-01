using System.Net;
using System.Security.Claims;
using System.Text.Json;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using MoneyManager.Application.Services.Assistant;
using MoneyManager.Presentation.RateLimiting;
using Xunit;

namespace MoneyManager.Tests.Presentation.RateLimiting;

public class AssistantRateLimiterPolicyTests
{
    private static HttpContext ContextFor(string? userId, string ip = "10.0.0.1")
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse(ip);
        if (userId is not null)
            context.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, userId)], "TestAuth"));
        return context;
    }

    private static RateLimiter CreateLimiter(AssistantRateLimiterPolicy policy, HttpContext context)
    {
        var partition = policy.GetPartition(context);
        return partition.Factory(partition.PartitionKey);
    }

    [Fact]
    public void GetPartition_ShouldPartitionByUserAndFallBackToIp()
    {
        // Arrange
        var policy = new AssistantRateLimiterPolicy(new AssistantOptions { RateLimitPerMinute = 5 });

        // Act
        var userA = policy.GetPartition(ContextFor("user-a", "10.0.0.1")).PartitionKey;
        var userASameIpOther = policy.GetPartition(ContextFor("user-a", "10.0.0.2")).PartitionKey;
        var userB = policy.GetPartition(ContextFor("user-b", "10.0.0.1")).PartitionKey;
        var anonymous = policy.GetPartition(ContextFor(null, "10.0.0.9")).PartitionKey;

        // Assert
        Assert.Equal("user:user-a", userA);
        Assert.Equal(userA, userASameIpOther);
        Assert.NotEqual(userA, userB);
        Assert.Equal("ip:10.0.0.9", anonymous);
    }

    [Fact]
    public void Limiter_AbovePermitsPerMinute_ShouldRefuse()
    {
        // Arrange
        var policy = new AssistantRateLimiterPolicy(new AssistantOptions { RateLimitPerMinute = 5 });
        using var limiter = CreateLimiter(policy, ContextFor("user-a"));

        // Act
        var leases = Enumerable.Range(0, 6).Select(_ => limiter.AttemptAcquire()).ToList();

        // Assert
        Assert.All(leases.Take(5), lease => Assert.True(lease.IsAcquired));
        Assert.False(leases[5].IsAcquired);
    }

    [Fact]
    public void Limiter_WithInvalidConfiguredLimit_ShouldAllowAtLeastOne()
    {
        // Arrange
        var policy = new AssistantRateLimiterPolicy(new AssistantOptions { RateLimitPerMinute = 0 });
        using var limiter = CreateLimiter(policy, ContextFor("user-a"));

        // Act & Assert
        Assert.True(limiter.AttemptAcquire().IsAcquired);
        Assert.False(limiter.AttemptAcquire().IsAcquired);
    }

    [Fact]
    public async Task OnRejected_ShouldWrite429WithMessageAndRetryAfter()
    {
        // Arrange
        var policy = new AssistantRateLimiterPolicy(new AssistantOptions { RateLimitPerMinute = 1 });
        var context = ContextFor("user-a");
        context.Response.Body = new MemoryStream();
        using var limiter = CreateLimiter(policy, context);
        limiter.AttemptAcquire();
        using var rejected = limiter.AttemptAcquire();

        // Act
        await policy.OnRejected!(new OnRejectedContext { HttpContext = context, Lease = rejected }, CancellationToken.None);

        // Assert
        Assert.Equal(StatusCodes.Status429TooManyRequests, context.Response.StatusCode);
        Assert.True(int.Parse(context.Response.Headers.RetryAfter.ToString()) > 0);
        context.Response.Body.Position = 0;
        using var document = await JsonDocument.ParseAsync(context.Response.Body);
        Assert.Equal(AssistantRateLimiterPolicy.RejectionMessage, document.RootElement.GetProperty("message").GetString());
    }
}
