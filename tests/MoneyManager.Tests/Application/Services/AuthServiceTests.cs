using NSubstitute;
using Xunit;
using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.DTOs.Response;
using MoneyManager.Application.Services;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Interfaces;
using MoneyManager.Observability;

namespace MoneyManager.Tests.Application.Services;

public class AuthServiceTests
{
    private readonly IUnitOfWork _unitOfWorkMock;
    private readonly ITokenService _tokenServiceMock;
    private readonly ISubscriptionService _subscriptionServiceMock;
    private readonly IProcessLogger _processLoggerMock;
    private readonly AuthService _authService;

    public AuthServiceTests()
    {
        _unitOfWorkMock = Substitute.For<IUnitOfWork>();
        _tokenServiceMock = Substitute.For<ITokenService>();
        _subscriptionServiceMock = Substitute.For<ISubscriptionService>();
        _processLoggerMock = Substitute.For<IProcessLogger>();
        _authService = new AuthService(_unitOfWorkMock, _tokenServiceMock, _subscriptionServiceMock, _processLoggerMock);
    }

    [Fact]
    public async Task RegisterAsync_WithValidRequest_ShouldCreateUser()
    {
        // Arrange
        var request = new RegisterRequestDto
        {
            Name = "John Doe",
            Email = "john@example.com",
            Password = "Password123"
        };

        var userRepository = Substitute.For<IUserRepository>();
        userRepository.GetByEmailAsync(request.Email).Returns((User?)null);
        userRepository.AddAsync(Arg.Any<User>()).Returns(x => x.Arg<User>());

        _unitOfWorkMock.Users.Returns(userRepository);

        _subscriptionServiceMock.InitializeFreeAsync(Arg.Any<string>())
            .Returns(new SubscriptionResponseDto());

        // Act
        var result = await _authService.RegisterAsync(request);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(request.Name, result.Name);
        Assert.Equal(request.Email, result.Email);
        await userRepository.Received(1).AddAsync(Arg.Any<User>());
    }

    [Fact]
    public async Task RegisterAsync_WithExistingEmail_ShouldThrowException()
    {
        // Arrange
        var request = new RegisterRequestDto
        {
            Name = "John Doe",
            Email = "existing@example.com",
            Password = "Password123"
        };

        var existingUser = new User { Id = "1", Email = request.Email };
        var userRepository = Substitute.For<IUserRepository>();
        userRepository.GetByEmailAsync(request.Email).Returns(existingUser);

        _unitOfWorkMock.Users.Returns(userRepository);

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(() => _authService.RegisterAsync(request));
    }

    [Fact]
    public async Task LoginAsync_WithValidCredentials_ShouldReturnAuthResponse()
    {
        // Arrange
        var request = new LoginRequestDto
        {
            Email = "john@example.com",
            Password = "Password123"
        };

        var passwordHash = BCrypt.Net.BCrypt.HashPassword(request.Password);
        var user = new User
        {
            Id = "1",
            Name = "John Doe",
            Email = request.Email,
            PasswordHash = passwordHash
        };

        var subscriptionRepository = Substitute.For<ISubscriptionRepository>();
        subscriptionRepository.GetByUserIdAsync(user.Id).Returns((Subscription?)null);

        var userRepository = Substitute.For<IUserRepository>();
        userRepository.GetByEmailAsync(request.Email).Returns(user);

        _unitOfWorkMock.Users.Returns(userRepository);
        _unitOfWorkMock.Subscriptions.Returns(subscriptionRepository);
        _tokenServiceMock.GenerateToken(user.Id, user.Email, user.Name, Arg.Any<IEnumerable<System.Security.Claims.Claim>>()).Returns("token");

        // Act
        var result = await _authService.LoginAsync(request);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(user.Name, result.Name);
        Assert.Equal("token", result.Token);
    }

    // --- Renovação de sessão ---

    [Fact]
    public async Task RefreshTokenAsync_WithValidToken_ShouldRotateTokenWithoutLoadingAllUsers()
    {
        // Arrange
        var user = UserWithRefreshToken("refresh-antigo", DateTime.UtcNow.AddDays(3));
        var userRepository = SetupUserRepositoryByRefreshToken(user);
        _tokenServiceMock.GenerateToken(user.Id, user.Email, user.Name, Arg.Any<IEnumerable<System.Security.Claims.Claim>>()).Returns("novo-access");
        _tokenServiceMock.GenerateRefreshToken().Returns("refresh-novo");

        // Act
        var result = await _authService.RefreshTokenAsync("refresh-antigo");

        // Assert
        Assert.Equal(user.Id, result.Id);
        Assert.Equal("novo-access", result.Token);
        Assert.Equal("refresh-novo", result.RefreshToken);
        await userRepository.Received(1).GetByRefreshTokenAsync("refresh-antigo");
        await userRepository.DidNotReceive().GetAllAsync();
        await userRepository.Received(1).UpdateAsync(Arg.Is<User>(u =>
            u.RefreshToken == "refresh-novo" && u.RefreshTokenExpiry > DateTime.UtcNow.AddDays(6)));
    }

    [Fact]
    public async Task RefreshTokenAsync_WithExpiredToken_ShouldThrowUnauthorized()
    {
        // Arrange
        var userRepository = SetupUserRepositoryByRefreshToken(UserWithRefreshToken("refresh-antigo", DateTime.UtcNow.AddMinutes(-1)));

        // Act & Assert
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _authService.RefreshTokenAsync("refresh-antigo"));
        await userRepository.DidNotReceiveWithAnyArgs().UpdateAsync(default!);
    }

    [Fact]
    public async Task RefreshTokenAsync_WithoutExpiry_ShouldThrowUnauthorized()
    {
        // Arrange
        SetupUserRepositoryByRefreshToken(UserWithRefreshToken("refresh-antigo", null));

        // Act & Assert
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _authService.RefreshTokenAsync("refresh-antigo"));
    }

    [Fact]
    public async Task RefreshTokenAsync_WithDeletedUser_ShouldThrowUnauthorized()
    {
        // Arrange
        var user = UserWithRefreshToken("refresh-antigo", DateTime.UtcNow.AddDays(3));
        user.IsDeleted = true;
        var userRepository = SetupUserRepositoryByRefreshToken(user);

        // Act & Assert
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _authService.RefreshTokenAsync("refresh-antigo"));
        await userRepository.DidNotReceiveWithAnyArgs().UpdateAsync(default!);
    }

    [Fact]
    public async Task RefreshTokenAsync_WithUnknownToken_ShouldThrowUnauthorized()
    {
        // Arrange
        SetupUserRepositoryByRefreshToken(UserWithRefreshToken("outro-token", DateTime.UtcNow.AddDays(3)));

        // Act & Assert
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _authService.RefreshTokenAsync("token-inexistente"));
    }

    // --- Revogação no logout ---

    [Fact]
    public async Task RevokeRefreshTokenAsync_ShouldClearTokenAndExpiry()
    {
        // Arrange
        var user = UserWithRefreshToken("refresh-antigo", DateTime.UtcNow.AddDays(3));
        var userRepository = SetupUserRepositoryByRefreshToken(user);
        userRepository.GetByIdAsync(user.Id).Returns(user);

        // Act
        await _authService.RevokeRefreshTokenAsync(user.Id);

        // Assert
        await userRepository.Received(1).UpdateAsync(Arg.Is<User>(u => u.RefreshToken == null && u.RefreshTokenExpiry == null));
    }

    [Fact]
    public async Task RevokeRefreshTokenAsync_ThenRefreshWithOldToken_ShouldThrowUnauthorized()
    {
        // Arrange
        var user = UserWithRefreshToken("refresh-antigo", DateTime.UtcNow.AddDays(3));
        var userRepository = SetupUserRepositoryByRefreshToken(user);
        userRepository.GetByIdAsync(user.Id).Returns(user);

        // Act
        await _authService.RevokeRefreshTokenAsync(user.Id);

        // Assert — o token anterior ao logout não renova mais a sessão
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _authService.RefreshTokenAsync("refresh-antigo"));
    }

    [Fact]
    public async Task RevokeRefreshTokenAsync_WithUnknownUser_ShouldNotUpdate()
    {
        // Arrange
        var userRepository = Substitute.For<IUserRepository>();
        userRepository.GetByIdAsync("inexistente").Returns((User?)null);
        _unitOfWorkMock.Users.Returns(userRepository);

        // Act
        await _authService.RevokeRefreshTokenAsync("inexistente");

        // Assert
        await userRepository.DidNotReceiveWithAnyArgs().UpdateAsync(default!);
    }

    private static User UserWithRefreshToken(string refreshToken, DateTime? expiry) => new()
    {
        Id = "6650a1b2c3d4e5f6a7b8c9d0",
        Name = "Pessoa",
        Email = "pessoa@exemplo.com",
        RefreshToken = refreshToken,
        RefreshTokenExpiry = expiry,
    };

    // O repositório devolve o usuário só enquanto o token dele for o pedido (como a consulta no banco)
    private IUserRepository SetupUserRepositoryByRefreshToken(User user)
    {
        var userRepository = Substitute.For<IUserRepository>();
        userRepository.GetByRefreshTokenAsync(Arg.Any<string>())
            .Returns(call => user.RefreshToken == call.Arg<string>() ? user : null);
        userRepository.UpdateAsync(Arg.Any<User>()).Returns(call => call.Arg<User>());

        var subscriptionRepository = Substitute.For<ISubscriptionRepository>();
        subscriptionRepository.GetByUserIdAsync(user.Id).Returns((Subscription?)null);

        _unitOfWorkMock.Users.Returns(userRepository);
        _unitOfWorkMock.Subscriptions.Returns(subscriptionRepository);
        return userRepository;
    }
}
