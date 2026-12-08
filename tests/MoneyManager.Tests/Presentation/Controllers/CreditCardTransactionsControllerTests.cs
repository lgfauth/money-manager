using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.DTOs.Response;
using MoneyManager.Application.Services;
using MoneyManager.Application.Validators;
using MoneyManager.Presentation.Controllers;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace MoneyManager.Tests.Presentation.Controllers;

public class CreditCardTransactionsControllerTests
{
    private const string UserId = "user-123";
    private const string TransactionId = "cct-1";

    private readonly ICreditCardTransactionService _service = Substitute.For<ICreditCardTransactionService>();
    private readonly CreditCardTransactionsController _controller;

    public CreditCardTransactionsControllerTests()
    {
        _controller = new CreditCardTransactionsController(
            _service,
            new CreateCreditCardTransactionValidator(),
            new UpdateCreditCardTransactionValidator())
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

    private static UpdateCreditCardTransactionRequestDto Request(DateTime purchaseDate) => new()
    {
        Description = "Mercado",
        CategoryId = "cat-2",
        TotalAmount = 120m,
        PurchaseDate = purchaseDate
    };

    private void StoredWithPurchaseDate(DateTime date) =>
        _service.GetByIdAsync(UserId, TransactionId)
            .Returns(new CreditCardTransactionResponseDto { Id = TransactionId, PurchaseDate = date });

    [Fact]
    public async Task Update_KeepingPurchaseDateOlderThan30Days_ShouldUpdate()
    {
        // Arrange
        var original = DateTime.UtcNow.Date.AddDays(-60);
        StoredWithPurchaseDate(original);
        var request = Request(original);
        var expected = new List<CreditCardTransactionResponseDto> { new() { Id = TransactionId } };
        _service.UpdateAsync(UserId, TransactionId, request).Returns(expected);

        // Act
        var result = await _controller.Update(TransactionId, request);

        // Assert
        var ok = Assert.IsType<OkObjectResult>(result);
        Assert.Same(expected, ok.Value);
    }

    [Fact]
    public async Task Update_ChangingPurchaseDateToOlderThan30Days_ShouldReturnBadRequest()
    {
        // Arrange
        var original = DateTime.UtcNow.Date.AddDays(-60);
        StoredWithPurchaseDate(original);

        // Act
        var result = await _controller.Update(TransactionId, Request(original.AddDays(-1)));

        // Assert
        Assert.IsType<BadRequestObjectResult>(result);
        await _service.DidNotReceive().UpdateAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<UpdateCreditCardTransactionRequestDto>());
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
    }
}
