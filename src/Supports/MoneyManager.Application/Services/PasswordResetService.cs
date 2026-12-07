using Microsoft.Extensions.Logging;
using MoneyManager.Application.DTOs.Response;
using MoneyManager.Application.Services.Email;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Exceptions;
using MoneyManager.Domain.Interfaces;

namespace MoneyManager.Application.Services;

/// <summary>
/// Recuperação de senha: pedido do link (sem revelar se a conta existe) e redefinição pelo token de
/// 1 hora. Logs só com o ID do usuário: nunca endereço nem token.
/// </summary>
public interface IPasswordResetService
{
    /// <summary>
    /// Pedido do link de recuperação. Responde sempre igual e depois do mesmo tempo mínimo
    /// (<see cref="PasswordResetService.MinimumResponseTime"/>): só uma conta existente e não excluída,
    /// dentro do limite de envios, recebe o link; o limite atingido não é revelado.
    /// </summary>
    Task<ForgotPasswordResponseDto> RequestAsync(string email);

    /// <summary>
    /// Define a nova senha pelo token do link: marca o token como usado, invalida os demais links de
    /// recuperação, encerra as sessões renováveis, confirma o e-mail e avisa o dono da conta. Lança
    /// <see cref="UserTokenException"/> com o código do motivo (inválido, vencido, usado ou de outro
    /// endereço).
    /// </summary>
    Task ResetAsync(string rawToken, string newPassword);
}

public class PasswordResetService : IPasswordResetService
{
    /// <summary>Validade do link de recuperação.</summary>
    public static readonly TimeSpan TokenValidity = TimeSpan.FromHours(1);

    /// <summary>Texto do placeholder <c>{{validade}}</c>.</summary>
    public const string TokenValidityText = "1 hora";

    /// <summary>Caminho da página do Web que recebe o link.</summary>
    public const string ResetPath = "/reset-password";

    /// <summary>
    /// Tempo mínimo de resposta do pedido, exista a conta ou não: o trabalho extra da conta existente
    /// (token e fila) fica escondido dentro dele.
    /// </summary>
    public static readonly TimeSpan MinimumResponseTime = TimeSpan.FromMilliseconds(600);

    /// <summary>Mensagem única do pedido de recuperação.</summary>
    public const string RequestMessage =
        "Se houver uma conta com esse e-mail, enviamos um link para criar uma nova senha. Confira também a caixa de spam.";

    private readonly IUnitOfWork _unitOfWork;
    private readonly IUserTokenService _userTokenService;
    private readonly IEmailOutboxService _emailOutboxService;
    private readonly EmailOptions _emailOptions;
    private readonly IEmailConfirmationEnforcementService _enforcementService;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<PasswordResetService> _logger;

    public PasswordResetService(
        IUnitOfWork unitOfWork,
        IUserTokenService userTokenService,
        IEmailOutboxService emailOutboxService,
        EmailOptions emailOptions,
        IEmailConfirmationEnforcementService enforcementService,
        TimeProvider timeProvider,
        ILogger<PasswordResetService> logger)
    {
        _unitOfWork = unitOfWork;
        _userTokenService = userTokenService;
        _emailOutboxService = emailOutboxService;
        _emailOptions = emailOptions;
        _enforcementService = enforcementService;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<ForgotPasswordResponseDto> RequestAsync(string email)
    {
        var startedAt = _timeProvider.GetTimestamp();
        try
        {
            await QueueResetLinkIfAllowedAsync(email.Trim());
        }
        finally
        {
            // Mesmo tempo para conta existente, inexistente, excluída ou no limite
            var remaining = MinimumResponseTime - _timeProvider.GetElapsedTime(startedAt);
            if (remaining > TimeSpan.Zero)
                await Task.Delay(remaining, _timeProvider);
        }

        return new ForgotPasswordResponseDto { Message = RequestMessage };
    }

    public async Task ResetAsync(string rawToken, string newPassword)
    {
        var token = await _userTokenService.FindAsync(rawToken, UserTokenPurpose.PasswordReset)
            ?? throw UserTokenException.Invalid();

        var user = await _unitOfWork.Users.GetByIdAsync(token.UserId);
        if (user == null || user.IsDeleted)
            throw UserTokenException.Invalid();

        // Um link enviado ao endereço antigo não redefine a senha depois de uma troca de e-mail
        if (!string.Equals(token.Email, user.Email, StringComparison.OrdinalIgnoreCase))
            throw UserTokenException.EmailMismatch();

        // Uso único: se outra requisição consumiu o token ao mesmo tempo, esta recebe "já usado"
        await _userTokenService.ConsumeAsync(token);

        var now = Now;
        user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(newPassword);
        // Encerra as sessões renováveis: o refresh token antigo deixa de valer
        user.RefreshToken = null;
        user.RefreshTokenExpiry = null;
        // O link chegou ao e-mail da conta: prova a posse do endereço
        var confirmsEmail = !user.EmailConfirmedAt.HasValue;
        if (confirmsEmail)
            user.EmailConfirmedAt = now;
        user.UpdatedAt = now;
        await _unitOfWork.Users.UpdateAsync(user);
        // E-mail confirmado agora: sai do bloqueio na próxima requisição
        if (confirmsEmail)
            _enforcementService.Forget(user.Id);

        await _userTokenService.InvalidateAllAsync(user.Id, UserTokenPurpose.PasswordReset);
        if (confirmsEmail)
            await _userTokenService.InvalidateAllAsync(user.Id, UserTokenPurpose.EmailConfirmation);

        _logger.LogInformation("Senha redefinida pelo link de recuperação para o usuário {UserId}", user.Id);

        await QueuePasswordChangedNoticeAsync(user);
    }

    /// <summary>Link da página de nova senha do Web com o token.</summary>
    public string BuildResetLink(string rawToken)
        => $"{_emailOptions.WebBaseUrl.TrimEnd('/')}{ResetPath}?token={Uri.EscapeDataString(rawToken)}";

    private async Task QueueResetLinkIfAllowedAsync(string email)
    {
        var user = await _unitOfWork.Users.GetByEmailAsync(email);
        if (user == null || user.IsDeleted)
            return;

        try
        {
            var now = Now;
            var recent = await _unitOfWork.EmailOutbox.GetCreatedAtByUserAndTypeSinceAsync(
                user.Id, EmailType.PasswordReset, now - EmailSendLimits.Window);

            if (EmailSendLimits.GetRetryAfter(recent, now).HasValue)
            {
                _logger.LogInformation(
                    "Pedido de recuperação de senha recusado pelo limite para o usuário {UserId}", user.Id);
                return;
            }

            var rawToken = await _userTokenService.IssueAsync(
                user.Id, UserTokenPurpose.PasswordReset, user.Email, TokenValidity);

            await _emailOutboxService.EnqueueAsync(
                EmailType.PasswordReset,
                user.Id,
                user.Email,
                new Dictionary<string, string>
                {
                    [EmailTemplateCatalog.Name] = user.Name,
                    [EmailTemplateCatalog.Link] = BuildResetLink(rawToken),
                    [EmailTemplateCatalog.Validity] = TokenValidityText,
                });

            _logger.LogInformation("Link de recuperação de senha enfileirado para o usuário {UserId}", user.Id);
        }
        catch (Exception ex)
        {
            // A resposta não pode mudar só para contas existentes: a falha fica no log
            _logger.LogWarning(
                "Falha ao enfileirar o link de recuperação de senha do usuário {UserId}: {ErrorType}",
                user.Id, ex.GetType().Name);
        }
    }

    private async Task QueuePasswordChangedNoticeAsync(User user)
    {
        try
        {
            await _emailOutboxService.EnqueueAsync(
                EmailType.PasswordChanged,
                user.Id,
                user.Email,
                new Dictionary<string, string>
                {
                    [EmailTemplateCatalog.Name] = user.Name,
                    [EmailTemplateCatalog.Email] = user.Email,
                });
        }
        catch (Exception ex)
        {
            // A senha já foi trocada: a falha do aviso não desfaz a redefinição
            _logger.LogWarning(
                "Falha ao enfileirar o aviso de senha alterada do usuário {UserId}: {ErrorType}",
                user.Id, ex.GetType().Name);
        }
    }

    private DateTime Now => _timeProvider.GetUtcNow().UtcDateTime;
}
