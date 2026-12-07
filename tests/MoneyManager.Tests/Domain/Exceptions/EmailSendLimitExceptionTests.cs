using MoneyManager.Domain.Exceptions;
using Xunit;

namespace MoneyManager.Tests.Domain.Exceptions;

public class EmailSendLimitExceptionTests
{
    [Theory]
    [InlineData(30, "Aguarde 1 minuto para pedir um novo e-mail.", 30)]
    [InlineData(150, "Aguarde 3 minutos para pedir um novo e-mail.", 150)]
    [InlineData(3600, "Você atingiu o limite de envios. Tente de novo em 1 hora.", 3600)]
    [InlineData(3601, "Você atingiu o limite de envios. Tente de novo em 2 horas.", 3601)]
    [InlineData(14 * 3600, "Você atingiu o limite de envios. Tente de novo em 14 horas.", 14 * 3600)]
    public void Constructor_ShouldDescribeTheWaitAndRoundSecondsUp(int seconds, string message, int retryAfterSeconds)
    {
        // Act
        var ex = new EmailSendLimitException(TimeSpan.FromSeconds(seconds));

        // Assert
        Assert.Equal(message, ex.Message);
        Assert.Equal(retryAfterSeconds, ex.RetryAfterSeconds);
    }

    [Fact]
    public void RetryAfterSeconds_ShouldBeAtLeastOne()
    {
        // Act
        var ex = new EmailSendLimitException(TimeSpan.FromMilliseconds(200));

        // Assert
        Assert.Equal(1, ex.RetryAfterSeconds);
    }
}
