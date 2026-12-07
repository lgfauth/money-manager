using MoneyManager.Application.Services;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Interfaces;
using NSubstitute;
using Xunit;

namespace MoneyManager.Tests.Application.Services;

public class EmailOutboxServiceTests
{
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly IEmailOutboxRepository _outbox = Substitute.For<IEmailOutboxRepository>();
    private readonly EmailOutboxService _service;

    public EmailOutboxServiceTests()
    {
        _unitOfWork.EmailOutbox.Returns(_outbox);
        _outbox.AddAsync(Arg.Any<EmailOutboxItem>()).Returns(call => call.Arg<EmailOutboxItem>());
        _service = new EmailOutboxService(_unitOfWork);
    }

    [Fact]
    public async Task EnqueueAsync_ShouldSavePendingItemDueNow()
    {
        // Arrange
        var before = DateTime.UtcNow;

        // Act
        var item = await _service.EnqueueAsync(
            EmailType.EmailConfirmation, "user-1", " maria@exemplo.com ",
            new Dictionary<string, string> { ["nome"] = "Maria", ["link"] = "https://x/confirm-email?token=t" });

        // Assert
        await _outbox.Received(1).AddAsync(item);
        Assert.Equal("user-1", item.UserId);
        Assert.Equal("maria@exemplo.com", item.ToEmail);
        Assert.Equal(EmailType.EmailConfirmation, item.Type);
        Assert.Equal(EmailOutboxStatus.Pending, item.Status);
        Assert.Equal(0, item.Attempts);
        Assert.InRange(item.NextAttemptAt, before, DateTime.UtcNow);
        Assert.Equal(item.CreatedAt, item.NextAttemptAt);
        Assert.Equal("Maria", item.Placeholders!["nome"]);
    }

    [Fact]
    public async Task EnqueueAsync_ShouldKeepOnlyPlaceholdersAllowedForTheType()
    {
        // Act — o aviso de troca de e-mail não aceita link
        var item = await _service.EnqueueAsync(
            EmailType.EmailChangedNotice, "user-1", "antigo@exemplo.com",
            new Dictionary<string, string> { ["Nome"] = "Maria", ["link"] = "https://x?token=t", ["extra"] = "x" });

        // Assert
        Assert.Equal(["nome"], item.Placeholders!.Keys);
    }

    [Fact]
    public async Task EnqueueAsync_WithoutUser_ShouldSaveWithoutUserId()
    {
        // Act
        var item = await _service.EnqueueAsync(EmailType.PasswordChanged, " ", "a@b.com", new Dictionary<string, string>());

        // Assert
        Assert.Null(item.UserId);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task EnqueueAsync_WithoutRecipient_ShouldThrowAndNotSave(string toEmail)
    {
        // Act & Assert
        await Assert.ThrowsAsync<ArgumentException>(() =>
            _service.EnqueueAsync(EmailType.PasswordChanged, "user-1", toEmail, new Dictionary<string, string>()));
        await _outbox.DidNotReceive().AddAsync(Arg.Any<EmailOutboxItem>());
    }
}
