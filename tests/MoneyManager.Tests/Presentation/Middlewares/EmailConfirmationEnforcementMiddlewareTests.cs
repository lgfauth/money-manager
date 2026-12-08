using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using MoneyManager.Application.Services;
using MoneyManager.Presentation.Controllers;
using MoneyManager.Presentation.Middlewares;
using NSubstitute;
using Xunit;

namespace MoneyManager.Tests.Presentation.Middlewares;

public class EmailConfirmationEnforcementMiddlewareTests
{
    private const string UserId = "6650a1b2c3d4e5f6a7b8c9d0";

    private readonly IEmailConfirmationEnforcementService _enforcement = Substitute.For<IEmailConfirmationEnforcementService>();
    private bool _nextCalled;

    public EmailConfirmationEnforcementMiddlewareTests()
    {
        _enforcement.IsEnabled.Returns(true);
        _enforcement.IsBlockedAsync(UserId).Returns(true);
    }

    [Fact]
    public async Task InvokeAsync_BlockedUserOnProtectedRoute_ShouldReturn403WithCode()
    {
        // Arrange
        var context = CreateContext(authenticated: true, new AuthorizeAttribute());

        // Act
        await RunAsync(context);

        // Assert
        Assert.False(_nextCalled);
        Assert.Equal(StatusCodes.Status403Forbidden, context.Response.StatusCode);
        var body = await ReadBodyAsync(context);
        Assert.Equal(EmailConfirmationEnforcementService.BlockedErrorCode, body.GetProperty("code").GetString());
        Assert.Equal(EmailConfirmationEnforcementService.BlockedMessage, body.GetProperty("message").GetString());
        Assert.Equal(403, body.GetProperty("statusCode").GetInt32());
    }

    [Fact]
    public async Task InvokeAsync_UserNotBlocked_ShouldPass()
    {
        // Arrange
        _enforcement.IsBlockedAsync(UserId).Returns(false);
        var context = CreateContext(authenticated: true, new AuthorizeAttribute());

        // Act
        await RunAsync(context);

        // Assert
        Assert.True(_nextCalled);
        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
    }

    [Fact]
    public async Task InvokeAsync_WithSwitchOff_ShouldPassWithoutChecking()
    {
        // Arrange
        _enforcement.IsEnabled.Returns(false);
        var context = CreateContext(authenticated: true, new AuthorizeAttribute());

        // Act
        await RunAsync(context);

        // Assert
        Assert.True(_nextCalled);
        await _enforcement.DidNotReceiveWithAnyArgs().IsBlockedAsync(default!);
    }

    [Fact]
    public async Task InvokeAsync_OnExceptionRoute_ShouldPassWithoutChecking()
    {
        // Arrange
        var context = CreateContext(authenticated: true, new AuthorizeAttribute(), new AllowUnconfirmedEmailAttribute());

        // Act
        await RunAsync(context);

        // Assert
        Assert.True(_nextCalled);
        await _enforcement.DidNotReceiveWithAnyArgs().IsBlockedAsync(default!);
    }

    [Fact]
    public async Task InvokeAsync_OnAnonymousRoute_ShouldPassEvenWithSession()
    {
        // Arrange: ex.: "Esqueci minha senha" com uma sessão aberta
        var context = CreateContext(authenticated: true, new AuthorizeAttribute(), new AllowAnonymousAttribute());

        // Act
        await RunAsync(context);

        // Assert
        Assert.True(_nextCalled);
        await _enforcement.DidNotReceiveWithAnyArgs().IsBlockedAsync(default!);
    }

    [Fact]
    public async Task InvokeAsync_OnRouteWithoutAuthorization_ShouldPass()
    {
        // Arrange: ex.: /health com o cookie de sessão
        var context = CreateContext(authenticated: true);

        // Act
        await RunAsync(context);

        // Assert
        Assert.True(_nextCalled);
    }

    [Fact]
    public async Task InvokeAsync_WithoutSession_ShouldPassAndLeaveThe401ToAuthorization()
    {
        // Arrange
        var context = CreateContext(authenticated: false, new AuthorizeAttribute());

        // Act
        await RunAsync(context);

        // Assert
        Assert.True(_nextCalled);
        await _enforcement.DidNotReceiveWithAnyArgs().IsBlockedAsync(default!);
    }

    [Fact]
    public async Task InvokeAsync_WithoutEndpoint_ShouldPass()
    {
        // Arrange
        var context = CreateContext(authenticated: true);
        context.SetEndpoint(null);

        // Act
        await RunAsync(context);

        // Assert
        Assert.True(_nextCalled);
    }

    // --- Lista de exceções nos controllers ---

    public static TheoryData<Type, string> ExceptionRoutes => new()
    {
        { typeof(AuthController), nameof(AuthController.Me) },
        { typeof(AuthController), nameof(AuthController.Refresh) },
        { typeof(AuthController), nameof(AuthController.Logout) },
        { typeof(AuthController), nameof(AuthController.ResendConfirmation) },
        { typeof(AuthController), nameof(AuthController.ConfirmEmail) },
        { typeof(ProfileController), nameof(ProfileController.GetProfile) },
        { typeof(ProfileController), nameof(ProfileController.UpdateEmail) },
        { typeof(AccountDeletionController), nameof(AccountDeletionController.GetDataCount) },
        { typeof(AccountDeletionController), nameof(AccountDeletionController.DeleteAccount) },
    };

    [Theory]
    [MemberData(nameof(ExceptionRoutes))]
    public void RequiresConfirmedEmail_OnExceptionRoutes_ShouldBeFalse(Type controller, string action)
    {
        // Arrange
        var context = CreateContext(authenticated: true, ActionMetadata(controller, action));

        // Act & Assert
        Assert.False(EmailConfirmationEnforcementMiddleware.RequiresConfirmedEmail(context));
    }

    [Theory]
    [InlineData(typeof(ProfileController), nameof(ProfileController.UpdateProfile))]
    [InlineData(typeof(ProfileController), nameof(ProfileController.ChangePassword))]
    [InlineData(typeof(TransactionsController), nameof(TransactionsController.GetAll))]
    [InlineData(typeof(TransactionsController), nameof(TransactionsController.Create))]
    public void RequiresConfirmedEmail_OnCommonRoutes_ShouldBeTrue(Type controller, string action)
    {
        // Arrange
        var context = CreateContext(authenticated: true, ActionMetadata(controller, action));

        // Act & Assert
        Assert.True(EmailConfirmationEnforcementMiddleware.RequiresConfirmedEmail(context));
    }

    [Theory]
    [InlineData(nameof(EmailPreferencesController.OptOut))]
    [InlineData(nameof(EmailPreferencesController.OneClick))]
    [InlineData(nameof(EmailPreferencesController.OneClickPage))]
    public void RequiresConfirmedEmail_OnAnonymousEmailPreferences_ShouldBeFalse(string action)
    {
        // Arrange — o link de desativação aberto com a sessão de uma conta bloqueada
        var context = CreateContext(authenticated: true, ActionMetadata(typeof(EmailPreferencesController), action));

        // Act & Assert
        Assert.False(EmailConfirmationEnforcementMiddleware.RequiresConfirmedEmail(context));
    }

    [Fact]
    public void AllowUnconfirmedEmail_ShouldBeOnlyOnTheExceptionRoutes()
    {
        // Arrange
        var expected = ExceptionRoutes
            .Select(row => $"{((Type)row[0]).Name}.{row[1]}")
            .OrderBy(name => name)
            .ToList();

        // Act
        var marked = typeof(AuthController).Assembly.GetTypes()
            .Where(type => typeof(ControllerBase).IsAssignableFrom(type))
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(method => method.IsDefined(typeof(AllowUnconfirmedEmailAttribute)))
                .Select(method => $"{type.Name}.{method.Name}"))
            .Concat(typeof(AuthController).Assembly.GetTypes()
                .Where(type => type.IsDefined(typeof(AllowUnconfirmedEmailAttribute)))
                .Select(type => $"{type.Name}.*"))
            .OrderBy(name => name)
            .ToList();

        // Assert
        Assert.Equal(expected, marked);
    }

    private async Task RunAsync(HttpContext context)
    {
        var middleware = new EmailConfirmationEnforcementMiddleware(
            _ =>
            {
                _nextCalled = true;
                return Task.CompletedTask;
            },
            NullLogger<EmailConfirmationEnforcementMiddleware>.Instance);

        await middleware.InvokeAsync(context, _enforcement);
    }

    private static DefaultHttpContext CreateContext(bool authenticated, params object[] metadata)
    {
        var context = new DefaultHttpContext();
        context.Response.Body = new MemoryStream();
        var identity = authenticated
            ? new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, UserId)], "Bearer")
            : new ClaimsIdentity();
        context.User = new ClaimsPrincipal(identity);
        context.SetEndpoint(new Endpoint(_ => Task.CompletedTask, new EndpointMetadataCollection(metadata), "teste"));
        return context;
    }

    /// <summary>Metadados como o MVC monta: atributos do controller e depois os da ação.</summary>
    private static object[] ActionMetadata(Type controller, string action)
    {
        var method = controller.GetMethod(action, BindingFlags.Public | BindingFlags.Instance)
            ?? throw new InvalidOperationException($"Ação {controller.Name}.{action} não encontrada");

        return controller.GetCustomAttributes(inherit: true)
            .Concat(method.GetCustomAttributes(inherit: true))
            .ToArray();
    }

    private static async Task<JsonElement> ReadBodyAsync(HttpContext context)
    {
        context.Response.Body.Position = 0;
        using var document = await JsonDocument.ParseAsync(context.Response.Body);
        return document.RootElement.Clone();
    }
}
