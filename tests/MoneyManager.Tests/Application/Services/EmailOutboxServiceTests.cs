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

    [Fact]
    public async Task EnqueueAsync_WithoutHeaders_ShouldSaveWithoutHeaders()
    {
        // Act
        var item = await _service.EnqueueAsync(
            EmailType.PasswordChanged, "user-1", "maria@exemplo.com", new Dictionary<string, string> { ["nome"] = "Maria" });

        // Assert
        Assert.Null(item.Headers);
    }

    [Fact]
    public async Task EnqueueAsync_WithHeaders_ShouldSaveThemWithThePlaceholders()
    {
        // Arrange
        var headers = new Dictionary<string, string>
        {
            ["List-Unsubscribe"] = "<https://api.x/api/email-preferences/inactivity-reminders/one-click?token=t>",
            ["List-Unsubscribe-Post"] = "List-Unsubscribe=One-Click",
        };

        // Act — o nome dos placeholders não diferencia maiúsculas e fica em minúsculas na fila
        var item = await _service.EnqueueAsync(
            EmailType.InactivityReminder, "user-1", "maria@exemplo.com",
            new Dictionary<string, string> { ["nome"] = "Maria", ["linkDescadastro"] = "https://x/opt-out?token=t", ["diasSemAcesso"] = "45" },
            headers);

        // Assert
        await _outbox.Received(1).AddAsync(item);
        Assert.Equal(headers, item.Headers);
        Assert.Equal("https://x/opt-out?token=t", item.Placeholders!["linkdescadastro"]);
        Assert.Equal("45", item.Placeholders["diassemacesso"]);
    }

    [Fact]
    public async Task EnqueueAsync_WithEmptyHeaders_ShouldSaveWithoutHeaders()
    {
        // Act
        var item = await _service.EnqueueAsync(
            EmailType.InactivityReminder, "user-1", "maria@exemplo.com", new Dictionary<string, string>(), new Dictionary<string, string>());

        // Assert
        Assert.Null(item.Headers);
    }

    [Theory]
    [InlineData("List Unsubscribe", "<https://x>")]
    [InlineData("List-Unsubscribe:", "<https://x>")]
    [InlineData("", "<https://x>")]
    [InlineData("List-Unsubscribe", "<https://x>\r\nBcc: outro@exemplo.com")]
    [InlineData("List-Unsubscribe", "<https://x>\nBcc: outro@exemplo.com")]
    [InlineData("List-Unsubscribe", " ")]
    public async Task EnqueueAsync_WithInvalidHeader_ShouldThrowAndNotSave(string name, string value)
    {
        // Arrange — quebra de linha no valor permitiria injetar outros cabeçalhos
        var headers = new Dictionary<string, string> { [name] = value };

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentException>(() =>
            _service.EnqueueAsync(EmailType.InactivityReminder, "user-1", "maria@exemplo.com", new Dictionary<string, string>(), headers));
        await _outbox.DidNotReceive().AddAsync(Arg.Any<EmailOutboxItem>());
    }
}
