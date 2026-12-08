using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.DTOs.Response;
using MoneyManager.Application.Services;
using MoneyManager.Application.Validators;
using MoneyManager.Domain.Enums;
using MoneyManager.Presentation.Controllers;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace MoneyManager.Tests.Presentation.Controllers;

public class TransactionsControllerTests
{
    private const string UserId = "user-123";
    private const string TransactionId = "tx-1";

    private readonly ITransactionService _service = Substitute.For<ITransactionService>();
    private readonly TransactionsController _controller;

    public TransactionsControllerTests()
    {
        _controller = new TransactionsController(
            _service,
            new CreateTransactionValidator(),
            NullLogger<TransactionsController>.Instance)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(
                        new[] { new Claim(ClaimTypes.NameIdentifier, UserId) },
                        "TestAuth"))
                }
            }
        };
    }

    private static CreateTransactionRequestDto Request(DateTime date) => new()
    {
        AccountId = "acc-1",
        CategoryId = "cat-2",
        Type = TransactionType.Expense,
        Amount = 39m,
        Date = date,
        Description = "Pix"
    };

    private void StoredWithDate(DateTime date) =>
        _service.GetByIdAsync(UserId, TransactionId)
            .Returns(new TransactionResponseDto { Id = TransactionId, Date = date });

    [Fact]
    public async Task Update_KeepingDateOlderThan30Days_ShouldUpdate()
    {
        // Arrange
        var original = DateTime.UtcNow.Date.AddDays(-60);
        StoredWithDate(original);
        var request = Request(original);
        var expected = new TransactionResponseDto { Id = TransactionId, Date = original };
        _service.UpdateAsync(UserId, TransactionId, request).Returns(expected);

        // Act
        var result = await _controller.Update(TransactionId, request);

        // Assert
        var ok = Assert.IsType<OkObjectResult>(result);
        Assert.Same(expected, ok.Value);
    }

    [Fact]
    public async Task Update_ChangingDateToOlderThan30Days_ShouldReturnBadRequest()
    {
        // Arrange
        var original = DateTime.UtcNow.Date.AddDays(-60);
        StoredWithDate(original);

        // Act
        var result = await _controller.Update(TransactionId, Request(original.AddDays(1)));

        // Assert
        Assert.IsType<BadRequestObjectResult>(result);
        await _service.DidNotReceive().UpdateAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CreateTransactionRequestDto>());
    }

    [Fact]
    public async Task Update_UnknownTransaction_ShouldReturnNotFound()
    {
        // Arrange
        _service.GetByIdAsync(UserId, TransactionId).ThrowsAsync(new KeyNotFoundException());

        // Act
        var result = await _controller.Update(TransactionId, Request(DateTime.UtcNow.Date));

        // Assert
        Assert.IsType<NotFoundObjectResult>(result);
        await _service.DidNotReceive().UpdateAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CreateTransactionRequestDto>());
    }
}
