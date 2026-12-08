using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using MoneyManager.Api.Administration.Controllers;
using MoneyManager.Api.Administration.Models;
using MoneyManager.Api.Administration.Services;
using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.DTOs.Response;
using MoneyManager.Application.Services;
using MoneyManager.Application.Validators;
using MoneyManager.Domain.Exceptions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace MoneyManager.Tests.Presentation.Controllers;

public class AdminUserActivityControllerTests
{
    private const string UserId = "507f1f77bcf86cd799439011";

    private readonly IUserActivityAdminService _activityService = Substitute.For<IUserActivityAdminService>();
    private readonly IValidator<UserActivityListRequestDto> _validator = Substitute.For<IValidator<UserActivityListRequestDto>>();
    private const string TypedEmail = "pessoa.sigilosa@exemplo.com";
    private const string Reason = "Conta sem uso há mais de 75 dias";
    private const string AdminName = "admin.ana";

    // Sem escapar acentos, para comparar o texto do motivo
    private static readonly JsonSerializerOptions ReadableJson = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly IInactiveAccountDeletionAdminService _deletionService = Substitute.For<IInactiveAccountDeletionAdminService>();
    private readonly IAdminAuditRecorder _audit = Substitute.For<IAdminAuditRecorder>();
    private readonly List<string> _auditedJson = [];
    private readonly AdminUserActivityController _controller;

    public AdminUserActivityControllerTests()
    {
        _controller = new AdminUserActivityController(
            _activityService,
            _validator,
            _deletionService,
            new InactiveAccountDeletionRequestValidator(),
            _audit,
            NullLogger<AdminUserActivityController>.Instance)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, AdminName)], "test")),
                },
            },
        };

        // Guarda tudo o que foi para a auditoria, serializado, para conferir que o e-mail não vai junto
        _audit.RecordAsync(default!, default!, default!, default, default, default, default)
            .ReturnsForAnyArgs(ci =>
            {
                _auditedJson.Add(JsonSerializer.Serialize(ci.Args(), ReadableJson));
                return Task.CompletedTask;
            });
    }

    [Fact]
    public async Task GetDeletionInfo_WhenUserExists_ShouldReturnOkWithInfo()
    {
        // Arrange
        var info = new InactiveAccountDeletionInfoResponseDto
        {
            UserId = UserId,
            Eligibility = nameof(InactiveAccountDeletionEligibility.Eligible),
            TotalDocuments = 42,
        };
        _deletionService.GetDeletionInfoAsync(UserId).Returns(info);

        // Act
        var result = await _controller.GetDeletionInfo(UserId);

        // Assert
        var ok = Assert.IsType<OkObjectResult>(result.Result);
        Assert.Same(info, ok.Value);
    }

    [Fact]
    public async Task GetDeletionInfo_WhenUserNotFound_ShouldReturnNotFound()
    {
        // Arrange
        _deletionService.GetDeletionInfoAsync(UserId).Returns((InactiveAccountDeletionInfoResponseDto?)null);

        // Act
        var result = await _controller.GetDeletionInfo(UserId);

        // Assert
        Assert.IsType<NotFoundObjectResult>(result.Result);
    }

    [Fact]
    public void GetDeletionInfo_ShouldBeReadOnlyForAnyAdminRole()
    {
        // Arrange
        var method = typeof(AdminUserActivityController).GetMethod(nameof(AdminUserActivityController.GetDeletionInfo))!;

        // Act
        var controllerPolicy = typeof(AdminUserActivityController).GetCustomAttribute<AuthorizeAttribute>()?.Policy;
        var methodAuthorize = method.GetCustomAttributes<AuthorizeAttribute>();
        var route = method.GetCustomAttribute<HttpGetAttribute>()?.Template;

        // Assert — GET sob a policy Viewer do controller, sem policy mais restrita no método
        Assert.Equal(AdminPolicies.Viewer, controllerPolicy);
        Assert.Empty(methodAuthorize);
        Assert.Equal("{userId}/deletion-info", route);
    }

    // --- Pedido de exclusão ---

    [Fact]
    public async Task RequestInactiveDeletion_WhenAccepted_ShouldReturnOkAndAuditTheReasonWithoutTheEmail()
    {
        // Arrange
        var created = new InactiveAccountDeletionRequestResponseDto
        {
            RequestId = "req-1", UserId = UserId, Status = "Pending", RequestedAt = DateTime.UtcNow,
        };
        _deletionService.RequestDeletionAsync(UserId, Arg.Any<InactiveAccountDeletionRequestDto>(), AdminName).Returns(created);

        // Act
        var result = await _controller.RequestInactiveDeletion(UserId, Body());

        // Assert
        var ok = Assert.IsType<OkObjectResult>(result.Result);
        Assert.Same(created, ok.Value);
        await _audit.Received(1).RecordAsync(
            AdminUserActivityController.RequestDeletionAction, AdminName, UserId,
            Arg.Any<object?>(), true, Arg.Any<object?>(), Arg.Is<string?>(e => e == null));
        var audited = Assert.Single(_auditedJson);
        Assert.Contains(Reason, audited);
        Assert.Contains("req-1", audited);
        Assert.DoesNotContain(TypedEmail, audited);
    }

    [Fact]
    public async Task RequestInactiveDeletion_WhenAlreadyQueued_ShouldReturnOkWithTheFlag()
    {
        // Arrange
        _deletionService.RequestDeletionAsync(UserId, Arg.Any<InactiveAccountDeletionRequestDto>(), AdminName)
            .Returns(new InactiveAccountDeletionRequestResponseDto { RequestId = "req-1", AlreadyQueued = true, Status = "Pending" });

        // Act
        var result = await _controller.RequestInactiveDeletion(UserId, Body());

        // Assert
        var ok = Assert.IsType<OkObjectResult>(result.Result);
        Assert.True(Assert.IsType<InactiveAccountDeletionRequestResponseDto>(ok.Value).AlreadyQueued);
        Assert.Contains("\"alreadyQueued\":true", Assert.Single(_auditedJson));
    }

    [Theory]
    [InlineData("", Reason)]
    [InlineData(TypedEmail, "curto")]
    public async Task RequestInactiveDeletion_WithInvalidBody_ShouldReturnBadRequestWithoutCallingTheService(string email, string reason)
    {
        // Act
        var result = await _controller.RequestInactiveDeletion(UserId, new InactiveAccountDeletionRequestDto { ConfirmEmail = email, Reason = reason });

        // Assert
        Assert.IsType<BadRequestObjectResult>(result.Result);
        await _deletionService.DidNotReceiveWithAnyArgs().RequestDeletionAsync(default!, default!, default!);
    }

    [Fact]
    public async Task RequestInactiveDeletion_WithoutBody_ShouldReturnBadRequest()
    {
        // Act
        var result = await _controller.RequestInactiveDeletion(UserId, null);

        // Assert
        Assert.IsType<BadRequestObjectResult>(result.Result);
    }

    [Fact]
    public async Task RequestInactiveDeletion_WhenNotEligible_ShouldReturnBadRequestWithTheCodeAndAuditTheRefusal()
    {
        // Arrange
        var eligibleAt = DateTime.UtcNow.AddDays(3);
        _deletionService.RequestDeletionAsync(UserId, Arg.Any<InactiveAccountDeletionRequestDto>(), AdminName)
            .ThrowsAsync(new InactiveAccountDeletionRejectedException("GracePeriodNotOver", "O prazo para a exclusão termina em 11/12/2026.", eligibleAt));

        // Act
        var result = await _controller.RequestInactiveDeletion(UserId, Body());

        // Assert
        var badRequest = Assert.IsType<BadRequestObjectResult>(result.Result);
        var body = JsonSerializer.Serialize(badRequest.Value);
        Assert.Contains("\"code\":\"GracePeriodNotOver\"", body);
        Assert.Contains("O prazo para a exclus", body);
        await _audit.Received(1).RecordAsync(
            AdminUserActivityController.RequestDeletionAction, AdminName, UserId,
            Arg.Any<object?>(), false, Arg.Any<object?>(), "GracePeriodNotOver");
        Assert.DoesNotContain(TypedEmail, Assert.Single(_auditedJson));
    }

    [Fact]
    public async Task RequestInactiveDeletion_WithDifferentEmail_ShouldReturnBadRequestAndNotAuditTheTypedEmail()
    {
        // Arrange
        _deletionService.RequestDeletionAsync(UserId, Arg.Any<InactiveAccountDeletionRequestDto>(), AdminName)
            .ThrowsAsync(new InactiveAccountDeletionRejectedException(
                InactiveAccountDeletionRejectedException.EmailMismatchCode, "O e-mail digitado não confere com o e-mail do usuário."));

        // Act
        var result = await _controller.RequestInactiveDeletion(UserId, Body());

        // Assert
        Assert.IsType<BadRequestObjectResult>(result.Result);
        var audited = Assert.Single(_auditedJson);
        Assert.Contains("EmailMismatch", audited);
        Assert.DoesNotContain(TypedEmail, audited);
    }

    [Fact]
    public async Task RequestInactiveDeletion_WhenUserNotFound_ShouldReturnNotFoundAndAuditIt()
    {
        // Arrange
        _deletionService.RequestDeletionAsync(UserId, Arg.Any<InactiveAccountDeletionRequestDto>(), AdminName)
            .ThrowsAsync(new KeyNotFoundException("Usuário não encontrado"));

        // Act
        var result = await _controller.RequestInactiveDeletion(UserId, Body());

        // Assert
        Assert.IsType<NotFoundObjectResult>(result.Result);
        await _audit.Received(1).RecordAsync(
            AdminUserActivityController.RequestDeletionAction, AdminName, UserId,
            Arg.Any<object?>(), false, Arg.Is<object?>(r => r == null), "UserNotFound");
    }

    [Fact]
    public async Task RequestInactiveDeletion_OnUnexpectedError_ShouldReturn500AndAuditOnlyTheErrorType()
    {
        // Arrange
        _deletionService.RequestDeletionAsync(UserId, Arg.Any<InactiveAccountDeletionRequestDto>(), AdminName)
            .ThrowsAsync(new TimeoutException($"falha com {TypedEmail}"));

        // Act
        var result = await _controller.RequestInactiveDeletion(UserId, Body());

        // Assert
        var error = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(StatusCodes.Status500InternalServerError, error.StatusCode);
        await _audit.Received(1).RecordAsync(
            AdminUserActivityController.RequestDeletionAction, AdminName, UserId,
            Arg.Any<object?>(), false, Arg.Is<object?>(r => r == null), nameof(TimeoutException));
        Assert.DoesNotContain(TypedEmail, Assert.Single(_auditedJson));
    }

    [Fact]
    public void RequestInactiveDeletion_ShouldBeAPostRestrictedToAdmin()
    {
        // Arrange
        var method = typeof(AdminUserActivityController).GetMethod(nameof(AdminUserActivityController.RequestInactiveDeletion))!;

        // Act
        var policies = method.GetCustomAttributes<AuthorizeAttribute>().Select(a => a.Policy).ToList();
        var route = method.GetCustomAttribute<HttpPostAttribute>()?.Template;

        // Assert — Viewer e Operator recebem 403 pela policy Admin
        Assert.Equal([AdminPolicies.Admin], policies);
        Assert.Equal("{userId}/inactive-deletion", route);
    }

    private static InactiveAccountDeletionRequestDto Body() => new() { ConfirmEmail = TypedEmail, Reason = Reason };
}
