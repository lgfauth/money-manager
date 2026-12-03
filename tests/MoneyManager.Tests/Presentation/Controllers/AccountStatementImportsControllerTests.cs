using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.DTOs.Response;
using MoneyManager.Application.Services;
using MoneyManager.Application.Validators;
using MoneyManager.Domain.Exceptions;
using MoneyManager.Presentation.Controllers;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace MoneyManager.Tests.Presentation.Controllers;

public class AccountStatementImportsControllerTests
{
    private const string UserId = "user-abc";
    private const string AccountId = "64b7f0c2a1b2c3d4e5f60718";
    private const string ImportId = "64b7f0c2a1b2c3d4e5f60799";

    private readonly IAccountStatementImportService _service = Substitute.For<IAccountStatementImportService>();
    private readonly AccountStatementImportsController _controller;

    public AccountStatementImportsControllerTests()
    {
        // Validator real: o controller é quem invoca a validação
        _controller = new AccountStatementImportsController(
            _service, new CreateStatementImportValidator(), new ConfirmStatementImportValidator())
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(
                        [new Claim(ClaimTypes.NameIdentifier, UserId)], "TestAuth"))
                }
            }
        };
    }

    private static IFormFile FormFile(string contentType, byte[] content, string name) =>
        new FormFile(new MemoryStream(content), 0, content.Length, "files", name)
        {
            Headers = new HeaderDictionary(),
            ContentType = contentType
        };

    private static IFormFile OfxFile(string name = "extrato.ofx") =>
        FormFile("application/x-ofx", Encoding.ASCII.GetBytes("OFXHEADER:100\n\n<OFX></OFX>"), name);

    private static IFormFile PdfFile() => FormFile("application/pdf", "%PDF-1.7 conteudo"u8.ToArray(), "extrato.pdf");

    // --- Create ---

    [Fact]
    public async Task Create_WithValidOfx_ShouldReturnCreatedWithJob()
    {
        // Arrange
        var created = new AccountStatementImportResponseDto { Id = ImportId, Status = "AwaitingReview" };
        _service.CreateAsync(UserId, Arg.Any<CreateStatementImportRequestDto>()).Returns(created);

        // Act
        var result = await _controller.Create(AccountId, [OfxFile()]);

        // Assert
        var obj = Assert.IsType<CreatedResult>(result);
        Assert.Equal(StatusCodes.Status201Created, obj.StatusCode);
        Assert.Same(created, obj.Value);
        Assert.Equal($"/api/account-statement-imports/{ImportId}", obj.Location);
        await _service.Received(1).CreateAsync(UserId, Arg.Is<CreateStatementImportRequestDto>(r =>
            r.AccountId == AccountId
            && r.Files.Count == 1
            && r.Files[0].FileName == "extrato.ofx"
            && r.Files[0].SizeBytes > 0));
    }

    [Fact]
    public async Task Create_WithPdf_ShouldReturnAcceptedWithQueuedJob()
    {
        // Arrange
        var queued = new AccountStatementImportResponseDto { Id = ImportId, Status = "Queued", SourceType = "Pdf" };
        _service.CreateAsync(UserId, Arg.Any<CreateStatementImportRequestDto>()).Returns(queued);

        // Act
        var result = await _controller.Create(AccountId, [PdfFile()]);

        // Assert
        var obj = Assert.IsType<AcceptedResult>(result);
        Assert.Equal(StatusCodes.Status202Accepted, obj.StatusCode);
        Assert.Same(queued, obj.Value);
        Assert.Equal($"/api/account-statement-imports/{ImportId}", obj.Location);
    }

    [Fact]
    public async Task Create_WithCsv_ShouldReturnBadRequestWithoutCallingService()
    {
        // Act
        var result = await _controller.Create(AccountId, [FormFile("text/csv", "data;valor"u8.ToArray(), "extrato.csv")]);

        // Assert
        Assert.IsType<BadRequestObjectResult>(result);
        await _service.DidNotReceive().CreateAsync(Arg.Any<string>(), Arg.Any<CreateStatementImportRequestDto>());
    }

    [Fact]
    public async Task Create_WithMixedTypes_ShouldReturnBadRequestWithoutCallingService()
    {
        // Act
        var result = await _controller.Create(AccountId, [PdfFile(), OfxFile()]);

        // Assert
        Assert.IsType<BadRequestObjectResult>(result);
        await _service.DidNotReceive().CreateAsync(Arg.Any<string>(), Arg.Any<CreateStatementImportRequestDto>());
    }

    [Fact]
    public async Task Create_WhenImageOrSpreadsheetIsInvalid_ShouldReturnBadRequest()
    {
        // Arrange
        _service.CreateAsync(UserId, Arg.Any<CreateStatementImportRequestDto>())
            .Throws(new ImageNormalizationException("Uma das imagens está corrompida."));

        // Act
        var result = await _controller.Create(AccountId, [FormFile("image/jpeg", [0xFF, 0xD8, 0xFF, 0x00], "p.jpg")]);

        // Assert
        Assert.IsType<BadRequestObjectResult>(result);
    }

    [Fact]
    public async Task Create_WhenSpreadsheetIsInvalid_ShouldReturnBadRequest()
    {
        // Arrange
        _service.CreateAsync(UserId, Arg.Any<CreateStatementImportRequestDto>())
            .Throws(new InvalidSpreadsheetException("Planilha inválida."));

        // Act
        var result = await _controller.Create(AccountId,
            [FormFile("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", [0x50, 0x4B, 0x03, 0x04], "extrato.xlsx")]);

        // Assert
        Assert.IsType<BadRequestObjectResult>(result);
    }

    [Fact]
    public async Task Create_WhenImageProcessingIsUnavailable_ShouldReturnServiceUnavailable()
    {
        // Arrange
        _service.CreateAsync(UserId, Arg.Any<CreateStatementImportRequestDto>())
            .Throws(new ImageProcessingUnavailableException("Indisponível."));

        // Act
        var result = await _controller.Create(AccountId, [FormFile("image/jpeg", [0xFF, 0xD8, 0xFF, 0x00], "p.jpg")]);

        // Assert
        var obj = Assert.IsAssignableFrom<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, obj.StatusCode);
    }

    [Fact]
    public async Task Create_WithTwoFiles_ShouldReturnBadRequestWithoutCallingService()
    {
        // Act
        var result = await _controller.Create(AccountId, [OfxFile(), OfxFile("outro.ofx")]);

        // Assert
        Assert.IsType<BadRequestObjectResult>(result);
        await _service.DidNotReceive().CreateAsync(Arg.Any<string>(), Arg.Any<CreateStatementImportRequestDto>());
    }

    [Fact]
    public async Task Create_WithoutFilesOrAccount_ShouldReturnBadRequest()
    {
        // Act
        var result = await _controller.Create(null, null);

        // Assert
        Assert.IsType<BadRequestObjectResult>(result);
        await _service.DidNotReceive().CreateAsync(Arg.Any<string>(), Arg.Any<CreateStatementImportRequestDto>());
    }

    [Fact]
    public async Task Create_WhenAccountNotFound_ShouldReturnNotFound()
    {
        // Arrange
        _service.CreateAsync(UserId, Arg.Any<CreateStatementImportRequestDto>())
            .ThrowsAsync(new KeyNotFoundException(AccountStatementImportService.AccountNotFoundMessage));

        // Act
        var result = await _controller.Create(AccountId, [OfxFile()]);

        // Assert
        Assert.IsType<NotFoundObjectResult>(result);
    }

    [Theory]
    [InlineData(AccountStatementImportEligibilityService.SyncedAccountMessage)]
    [InlineData(AccountStatementImportService.ActiveImportMessage)]
    public async Task Create_WhenServiceReportsConflict_ShouldReturnConflict(string message)
    {
        // Arrange
        _service.CreateAsync(UserId, Arg.Any<CreateStatementImportRequestDto>())
            .ThrowsAsync(new StatementImportConflictException(message));

        // Act
        var result = await _controller.Create(AccountId, [OfxFile()]);

        // Assert
        Assert.Equal(StatusCodes.Status409Conflict, Assert.IsType<ObjectResult>(result).StatusCode);
    }

    [Fact]
    public async Task Create_WhenOfxIsInvalid_ShouldReturnBadRequest()
    {
        // Arrange
        _service.CreateAsync(UserId, Arg.Any<CreateStatementImportRequestDto>())
            .ThrowsAsync(new InvalidStatementFileException("Este arquivo é um extrato de cartão de crédito."));

        // Act
        var result = await _controller.Create(AccountId, [OfxFile()]);

        // Assert
        Assert.IsType<BadRequestObjectResult>(result);
    }

    [Fact]
    public async Task Create_WithCashAccount_ShouldReturnBadRequest()
    {
        // Arrange
        _service.CreateAsync(UserId, Arg.Any<CreateStatementImportRequestDto>())
            .ThrowsAsync(new StatementImportValidationException(AccountStatementImportEligibilityService.UnsupportedAccountTypeMessage));

        // Act
        var result = await _controller.Create(AccountId, [OfxFile()]);

        // Assert
        Assert.IsType<BadRequestObjectResult>(result);
    }

    // --- Queries ---

    [Fact]
    public async Task GetAccounts_ShouldReturnOkWithAccounts()
    {
        // Arrange
        IReadOnlyList<StatementImportAccountResponseDto> accounts = [new() { Id = AccountId, Name = "Nubank" }];
        _service.GetAccountsAsync(UserId).Returns(accounts);

        // Act
        var result = await _controller.GetAccounts();

        // Assert
        Assert.Same(accounts, Assert.IsType<OkObjectResult>(result).Value);
    }

    [Fact]
    public async Task GetRecent_ShouldReturnOkWithUserImports()
    {
        // Arrange
        IReadOnlyList<AccountStatementImportResponseDto> imports = [new() { Id = ImportId }];
        _service.GetRecentAsync(UserId).Returns(imports);

        // Act
        var result = await _controller.GetRecent();

        // Assert
        Assert.Same(imports, Assert.IsType<OkObjectResult>(result).Value);
    }

    [Fact]
    public async Task GetById_WhenFound_ShouldReturnOk()
    {
        // Arrange
        var dto = new AccountStatementImportResponseDto { Id = ImportId, Status = "AwaitingReview" };
        _service.GetByIdAsync(UserId, ImportId).Returns(dto);

        // Act
        var result = await _controller.GetById(ImportId);

        // Assert
        Assert.Same(dto, Assert.IsType<OkObjectResult>(result).Value);
    }

    [Fact]
    public async Task GetById_WhenFromAnotherUser_ShouldReturnNotFound()
    {
        // Arrange
        _service.GetByIdAsync(UserId, ImportId).ThrowsAsync(new KeyNotFoundException(AccountStatementImportService.ImportNotFoundMessage));

        // Act
        var result = await _controller.GetById(ImportId);

        // Assert
        Assert.IsType<NotFoundObjectResult>(result);
    }

    // --- Confirm ---

    private static ConfirmStatementImportRequestDto ConfirmRequest() => new()
    {
        Items = [new ConfirmStatementImportItemRequestDto
        {
            Id = "a", Description = "Padaria", Amount = 10m, Type = "Expense", Date = new DateTime(2026, 11, 20)
        }]
    };

    [Fact]
    public async Task Confirm_WhenSuccessful_ShouldReturnOk()
    {
        // Arrange
        var dto = new AccountStatementImportResponseDto { Id = ImportId, Status = "Confirmed" };
        _service.ConfirmAsync(UserId, ImportId, Arg.Any<ConfirmStatementImportRequestDto>()).Returns(dto);

        // Act
        var result = await _controller.Confirm(ImportId, ConfirmRequest());

        // Assert
        Assert.Same(dto, Assert.IsType<OkObjectResult>(result).Value);
    }

    [Fact]
    public async Task Confirm_WithoutItems_ShouldReturnBadRequestWithoutCallingService()
    {
        // Act
        var result = await _controller.Confirm(ImportId, new ConfirmStatementImportRequestDto());

        // Assert
        Assert.IsType<BadRequestObjectResult>(result);
        await _service.DidNotReceive().ConfirmAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<ConfirmStatementImportRequestDto>());
    }

    [Fact]
    public async Task Confirm_WhenItemsAreInvalid_ShouldReturnBadRequest()
    {
        // Arrange
        _service.ConfirmAsync(UserId, ImportId, Arg.Any<ConfirmStatementImportRequestDto>())
            .ThrowsAsync(new StatementImportValidationException("inválido", ["Padaria (20/11): informe a data."]));

        // Act
        var result = await _controller.Confirm(ImportId, ConfirmRequest());

        // Assert
        Assert.IsType<BadRequestObjectResult>(result);
    }

    [Fact]
    public async Task Confirm_WhenAlreadyConfirmingOrSynced_ShouldReturnConflict()
    {
        // Arrange
        _service.ConfirmAsync(UserId, ImportId, Arg.Any<ConfirmStatementImportRequestDto>())
            .ThrowsAsync(new StatementImportConflictException(AccountStatementImportService.NotAwaitingReviewMessage));

        // Act
        var result = await _controller.Confirm(ImportId, ConfirmRequest());

        // Assert
        Assert.Equal(StatusCodes.Status409Conflict, Assert.IsType<ObjectResult>(result).StatusCode);
    }

    [Fact]
    public async Task Confirm_WhenFromAnotherUser_ShouldReturnNotFound()
    {
        // Arrange
        _service.ConfirmAsync(UserId, ImportId, Arg.Any<ConfirmStatementImportRequestDto>())
            .ThrowsAsync(new KeyNotFoundException(AccountStatementImportService.ImportNotFoundMessage));

        // Act
        var result = await _controller.Confirm(ImportId, ConfirmRequest());

        // Assert
        Assert.IsType<NotFoundObjectResult>(result);
    }

    // --- Discard ---

    [Fact]
    public async Task Discard_WhenAllowed_ShouldReturnNoContent()
    {
        // Act
        var result = await _controller.Discard(ImportId);

        // Assert
        Assert.IsType<NoContentResult>(result);
        await _service.Received(1).DiscardAsync(UserId, ImportId);
    }

    [Fact]
    public async Task Discard_WhenStateDoesNotAllow_ShouldReturnConflict()
    {
        // Arrange
        _service.DiscardAsync(UserId, ImportId)
            .ThrowsAsync(new StatementImportConflictException(AccountStatementImportService.CannotDiscardMessage));

        // Act
        var result = await _controller.Discard(ImportId);

        // Assert
        Assert.Equal(StatusCodes.Status409Conflict, Assert.IsType<ObjectResult>(result).StatusCode);
    }

    [Fact]
    public async Task Discard_WhenFromAnotherUser_ShouldReturnNotFound()
    {
        // Arrange
        _service.DiscardAsync(UserId, ImportId).ThrowsAsync(new KeyNotFoundException(AccountStatementImportService.ImportNotFoundMessage));

        // Act
        var result = await _controller.Discard(ImportId);

        // Assert
        Assert.IsType<NotFoundObjectResult>(result);
    }
}
