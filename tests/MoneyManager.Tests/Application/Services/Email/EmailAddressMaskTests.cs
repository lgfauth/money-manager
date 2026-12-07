using MoneyManager.Application.Services.Email;
using Xunit;

namespace MoneyManager.Tests.Application.Services.Email;

public class EmailAddressMaskTests
{
    [Theory]
    [InlineData("maria@exemplo.com", "m***@exemplo.com")]
    [InlineData("  joao.silva@empresa.com.br ", "j***@empresa.com.br")]
    [InlineData("a@b.co", "a***@b.co")]
    public void Mask_WithAddress_ShouldKeepOnlyTheFirstLetterAndTheDomain(string email, string expected)
    {
        // Act
        var masked = EmailAddressMask.Mask(email);

        // Assert
        Assert.Equal(expected, masked);
    }

    [Theory]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData("sem-arroba", "***")]
    [InlineData("@exemplo.com", "***")]
    public void Mask_WithEmptyOrInvalidAddress_ShouldNotExposeIt(string? email, string expected)
    {
        // Act
        var masked = EmailAddressMask.Mask(email);

        // Assert
        Assert.Equal(expected, masked);
    }
}
