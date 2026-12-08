using System.Net;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Http;
using MoneyManager.Presentation.RateLimiting;
using Xunit;

namespace MoneyManager.Tests.Presentation.RateLimiting;

public class EmailPreferencesRateLimiterPolicyTests
{
    private static HttpContext ContextFor(string ip)
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse(ip);
        return context;
    }

    [Fact]
    public void GetPartition_ShouldPartitionByIp()
    {
        // Arrange
        var policy = new EmailPreferencesRateLimiterPolicy();

        // Act
        var first = policy.GetPartition(ContextFor("10.0.0.1")).PartitionKey;
        var same = policy.GetPartition(ContextFor("10.0.0.1")).PartitionKey;
        var other = policy.GetPartition(ContextFor("10.0.0.2")).PartitionKey;

        // Assert
        Assert.Equal("ip:10.0.0.1", first);
        Assert.Equal(first, same);
        Assert.NotEqual(first, other);
    }

    [Fact]
    public void Limiter_AbovePermitsPerMinute_ShouldRefuse()
    {
        // Arrange
        var policy = new EmailPreferencesRateLimiterPolicy();
        var partition = policy.GetPartition(ContextFor("10.0.0.1"));
        using var limiter = partition.Factory(partition.PartitionKey);

        // Act
        var granted = Enumerable.Range(0, EmailPreferencesRateLimiterPolicy.PermitLimit)
            .Select(_ => limiter.AttemptAcquire())
            .ToList();
        using var refused = limiter.AttemptAcquire();

        // Assert
        Assert.All(granted, lease => Assert.True(lease.IsAcquired));
        Assert.False(refused.IsAcquired);
        granted.ForEach(lease => lease.Dispose());
    }
}
