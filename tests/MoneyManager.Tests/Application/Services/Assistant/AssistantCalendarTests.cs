using MoneyManager.Application.Services.Assistant;
using Xunit;

namespace MoneyManager.Tests.Application.Services.Assistant;

public class AssistantCalendarTests
{
    [Theory]
    // 01/12 12:00 em Brasília
    [InlineData("2026-12-01T15:00:00Z", "2026-12-01T03:00:00Z", "2026-12-02T03:00:00Z")]
    // 01/12 23:59 em Brasília (já 02/12 em UTC)
    [InlineData("2026-12-02T02:59:00Z", "2026-12-01T03:00:00Z", "2026-12-02T03:00:00Z")]
    // 02/12 00:01 em Brasília
    [InlineData("2026-12-02T03:01:00Z", "2026-12-02T03:00:00Z", "2026-12-03T03:00:00Z")]
    public void Day_ShouldUseBrazilCalendar(string now, string expectedStart, string expectedEnd)
    {
        // Act
        var (start, end) = AssistantCalendar.Day(DateTimeOffset.Parse(now));

        // Assert
        Assert.Equal(DateTime.Parse(expectedStart).ToUniversalTime(), start);
        Assert.Equal(DateTime.Parse(expectedEnd).ToUniversalTime(), end);
        Assert.Equal(DateTimeKind.Utc, start.Kind);
    }

    [Theory]
    // 31/12 22:00 em Brasília ainda é dezembro, embora já seja 2027 em UTC
    [InlineData("2027-01-01T01:00:00Z", "2026-12-01T03:00:00Z", "2027-01-01T03:00:00Z")]
    // 01/01 00:30 em Brasília
    [InlineData("2027-01-01T03:30:00Z", "2027-01-01T03:00:00Z", "2027-02-01T03:00:00Z")]
    public void Month_ShouldUseBrazilCalendar(string now, string expectedStart, string expectedEnd)
    {
        // Act
        var (start, end) = AssistantCalendar.Month(DateTimeOffset.Parse(now));

        // Assert
        Assert.Equal(DateTime.Parse(expectedStart).ToUniversalTime(), start);
        Assert.Equal(DateTime.Parse(expectedEnd).ToUniversalTime(), end);
    }

    [Fact]
    public void ToBrazilTime_ShouldConvertFromUtc()
    {
        // Act
        var local = AssistantCalendar.ToBrazilTime(new DateTime(2026, 12, 2, 3, 0, 0, DateTimeKind.Utc));

        // Assert
        Assert.Equal(new DateTime(2026, 12, 2, 0, 0, 0), local);
    }
}
