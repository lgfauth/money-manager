using MoneyManager.Application.Services.Email;
using Xunit;

namespace MoneyManager.Tests.Application.Services.Email;

public class EmailOptionsTests
{
    [Fact]
    public void Defaults_ShouldUseLogProviderAndBeValid()
    {
        // Act
        var options = new EmailOptions();

        // Assert
        Assert.True(options.UsesLog);
        Assert.False(options.UsesResend);
        Assert.Empty(options.GetValidationErrors());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("${Email__ResendApiKey}")]
    public void Resend_WithoutKey_ShouldBeInvalid(string? apiKey)
    {
        // Arrange
        var options = new EmailOptions { Provider = "Resend", ResendApiKey = apiKey };

        // Act
        var errors = options.GetValidationErrors();

        // Assert
        Assert.Contains(errors, e => e.Contains("ResendApiKey"));
    }

    [Fact]
    public void Resend_WithKey_ShouldBeValidRegardlessOfCase()
    {
        // Arrange
        var options = new EmailOptions { Provider = "resend", ResendApiKey = "re_123" };

        // Assert
        Assert.True(options.UsesResend);
        Assert.Empty(options.GetValidationErrors());
    }

    [Fact]
    public void UnknownProvider_ShouldBeInvalid()
    {
        // Assert
        Assert.Contains(new EmailOptions { Provider = "Smtp" }.GetValidationErrors(), e => e.Contains("Provider"));
    }

    [Theory]
    [InlineData("", "http://localhost:3000", "FromAddress")]
    [InlineData("sem-arroba", "http://localhost:3000", "FromAddress")]
    [InlineData("a@b.com", "localhost:3000", "WebBaseUrl")]
    [InlineData("a@b.com", "ftp://moneymanager.com.br", "WebBaseUrl")]
    public void InvalidSenderOrUrl_ShouldBeInvalid(string fromAddress, string webBaseUrl, string field)
    {
        // Arrange
        var options = new EmailOptions { FromAddress = fromAddress, WebBaseUrl = webBaseUrl };

        // Assert
        Assert.Contains(options.GetValidationErrors(), e => e.Contains(field));
    }

    [Theory]
    [InlineData("")]
    [InlineData("api.moneymanager.com.br")]
    [InlineData("ftp://api.moneymanager.com.br")]
    public void InvalidApiBaseUrl_ShouldBeInvalid(string apiBaseUrl)
    {
        // Arrange
        var options = new EmailOptions { ApiBaseUrl = apiBaseUrl };

        // Assert
        Assert.Contains(options.GetValidationErrors(), e => e.Contains("ApiBaseUrl"));
    }

    [Fact]
    public void ApiBaseUrl_ShouldDefaultToTheLocalApi()
    {
        // Assert
        Assert.Equal("http://localhost:5000", new EmailOptions().ApiBaseUrl);
    }
}
