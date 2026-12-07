using MoneyManager.Application.Services.Email;
using Xunit;

namespace MoneyManager.Tests.Application.Services.Email;

public class EmailSendLimitsTests
{
    private static readonly DateTime Now = new(2026, 12, 7, 15, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void GetRetryAfter_WithoutRecentEmails_ShouldAllow()
    {
        Assert.Null(EmailSendLimits.GetRetryAfter([], Now));
    }

    [Fact]
    public void GetRetryAfter_LessThanThreeMinutesAfterTheLast_ShouldWaitTheRest()
    {
        // Act
        var wait = EmailSendLimits.GetRetryAfter([Now.AddMinutes(-10), Now.AddSeconds(-30)], Now);

        // Assert
        Assert.Equal(TimeSpan.FromSeconds(150), wait);
    }

    [Fact]
    public void GetRetryAfter_ExactlyThreeMinutesAfterTheLast_ShouldAllow()
    {
        Assert.Null(EmailSendLimits.GetRetryAfter([Now.AddMinutes(-3)], Now));
    }

    [Fact]
    public void GetRetryAfter_WithFourInTheLastDay_ShouldAllowTheFifth()
    {
        Assert.Null(EmailSendLimits.GetRetryAfter(
            [Now.AddHours(-1), Now.AddHours(-2), Now.AddHours(-3), Now.AddHours(-4)], Now));
    }

    [Fact]
    public void GetRetryAfter_WithFiveInTheLastDay_ShouldWaitUntilTheFifthMostRecentLeavesTheWindow()
    {
        // Arrange — em qualquer ordem; o 5º mais recente foi há 10 horas
        var recent = new[] { Now.AddHours(-10), Now.AddHours(-1), Now.AddHours(-5), Now.AddHours(-2), Now.AddHours(-3) };

        // Act
        var wait = EmailSendLimits.GetRetryAfter(recent, Now);

        // Assert
        Assert.Equal(TimeSpan.FromHours(14), wait);
    }

    [Fact]
    public void GetRetryAfter_WithBothLimits_ShouldUseTheLongestWait()
    {
        // Arrange — o último há 1 minuto e 5 no dia
        var recent = new[] { Now.AddMinutes(-1), Now.AddHours(-1), Now.AddHours(-2), Now.AddHours(-3), Now.AddHours(-23) };

        // Act
        var wait = EmailSendLimits.GetRetryAfter(recent, Now);

        // Assert
        Assert.Equal(TimeSpan.FromHours(1), wait);
    }

    [Fact]
    public void GetRetryAfter_ShouldIgnoreEmailsOlderThanTheWindow()
    {
        // Arrange — 4 dentro da janela e 3 fora
        var recent = new[]
        {
            Now.AddHours(-1), Now.AddHours(-2), Now.AddHours(-3), Now.AddHours(-4),
            Now.AddHours(-24), Now.AddHours(-30), Now.AddDays(-3),
        };

        // Act & Assert
        Assert.Null(EmailSendLimits.GetRetryAfter(recent, Now));
    }
}
