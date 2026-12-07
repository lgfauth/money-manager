using Microsoft.Extensions.Logging;
using MoneyManager.Application.DTOs.Response;
using MoneyManager.Application.Services.Email;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Exceptions;
using MoneyManager.Domain.Interfaces;

namespace MoneyManager.Application.Services;

/// <summary>
/// Confirmação de e-mail: prazo de 7 dias, token de 7 dias enviado no cadastro, na troca de e-mail e
/// no reenvio (com limites), e confirmação pelo link, sem sessão. Logs só com o ID do usuário: nunca
/// endereço nem token.
/// </summary>
public interface IEmailConfirmationService
{
    /// <summary>
    /// Zera a confirmação e define o prazo (agora + <see cref="EmailConfirmationService.ConfirmationPeriod"/>).
    /// Só altera o objeto; quem chama grava o usuário.
    /// </summary>
    void StartConfirmationPeriod(User user);

    /// <summary>
    /// Emite o token e enfileira o e-mail de confirmação do usuário recém-cadastrado. Nunca lança:
    /// uma falha fica no log e não impede o cadastro (o usuário pode pedir o reenvio).
    /// </summary>
    Task QueueForRegistrationAsync(User user);

    /// <summary>
    /// Depois da troca de e-mail já gravada: tira a situação antiga do cache do bloqueio (o novo prazo
    /// vale na próxima requisição), invalida os tokens de confirmação anteriores, enfileira a
    /// confirmação para o endereço novo e o aviso de troca para <paramref name="previousEmail"/>.
    /// Nunca lança: uma falha fica no log e não desfaz a troca.
    /// </summary>
    Task QueueForEmailChangeAsync(User user, string previousEmail);

    /// <summary>
    /// Reenvio pedido pelo usuário: invalida os links anteriores e enfileira um novo. Lança
    /// <see cref="EmailSendLimitException"/> se o limite de envios foi atingido.
    /// </summary>
    Task<ResendEmailConfirmationResponseDto> ResendAsync(string userId);

    /// <summary>
    /// Confirma o e-mail pelo token do link. Lança <see cref="UserTokenException"/> com o código do
    /// motivo (inválido, vencido, usado ou de outro endereço).
    /// </summary>
    Task<ConfirmEmailResponseDto> ConfirmAsync(string rawToken);
}

public class EmailConfirmationService : IEmailConfirmationService
{
    /// <summary>Prazo de uso antes de exigir a confirmação (cadastro ou troca de e-mail).</summary>
    public static readonly TimeSpan ConfirmationPeriod = TimeSpan.FromDays(7);

    /// <summary>Validade do link de confirmação.</summary>
    public static readonly TimeSpan TokenValidity = TimeSpan.FromDays(7);

    /// <summary>Texto do placeholder <c>{{validade}}</c>.</summary>
    public const string TokenValidityText = "7 dias";

    /// <summary>Caminho da página do Web que recebe o link.</summary>
    public const string ConfirmPath = "/confirm-email";

    private readonly IUnitOfWork _unitOfWork;
    private readonly IUserTokenService _userTokenService;
    private readonly IEmailOutboxService _emailOutboxService;
    private readonly EmailOptions _emailOptions;
    private readonly IEmailConfirmationEnforcementService _enforcementService;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<EmailConfirmationService> _logger;

    public EmailConfirmationService(
        IUnitOfWork unitOfWork,
        IUserTokenService userTokenService,
        IEmailOutboxService emailOutboxService,
        EmailOptions emailOptions,
        IEmailConfirmationEnforcementService enforcementService,
        TimeProvider timeProvider,
        ILogger<EmailConfirmationService> logger)
    {
        _unitOfWork = unitOfWork;
        _userTokenService = userTokenService;
        _emailOutboxService = emailOutboxService;
        _emailOptions = emailOptions;
        _enforcementService = enforcementService;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public void StartConfirmationPeriod(User user)
    {
        user.EmailConfirmedAt = null;
        user.EmailConfirmationDeadline = Now + ConfirmationPeriod;
    }

    public async Task QueueForRegistrationAsync(User user)
    {
        try
        {
            await IssueAndQueueAsync(user);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                "Falha ao enfileirar a confirmação de e-mail do cadastro do usuário {UserId}: {ErrorType}",
                user.Id, ex.GetType().Name);
        }
    }

    public async Task QueueForEmailChangeAsync(User user, string previousEmail)
    {
        // Novo prazo de 7 dias: quem estava bloqueado volta a usar na próxima requisição
        _enforcementService.Forget(user.Id);

        // Emitir o token já invalida os anteriores; mesmo que o envio falhe, os links antigos são
        // recusados por apontarem para outro endereço
        try
        {
            await IssueAndQueueAsync(user);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                "Falha ao enfileirar a confirmação do novo e-mail do usuário {UserId}: {ErrorType}",
                user.Id, ex.GetType().Name);
        }

        if (string.IsNullOrWhiteSpace(previousEmail))
            return;

        try
        {
            await _emailOutboxService.EnqueueAsync(
                EmailType.EmailChangedNotice,
                user.Id,
                previousEmail,
                new Dictionary<string, string>
                {
                    [EmailTemplateCatalog.Name] = user.Name,
                    [EmailTemplateCatalog.Email] = previousEmail,
                });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                "Falha ao enfileirar o aviso de troca de e-mail do usuário {UserId}: {ErrorType}",
                user.Id, ex.GetType().Name);
        }
    }

    public async Task<ResendEmailConfirmationResponseDto> ResendAsync(string userId)
    {
        var user = await _unitOfWork.Users.GetByIdAsync(userId);
        if (user == null || user.IsDeleted)
            throw new KeyNotFoundException("User not found");

        if (user.EmailConfirmedAt.HasValue)
            return new ResendEmailConfirmationResponseDto { Status = ResendEmailConfirmationStatus.AlreadyConfirmed };

        var now = Now;
        var recent = await _unitOfWork.EmailOutbox.GetCreatedAtByUserAndTypeSinceAsync(
            user.Id, EmailType.EmailConfirmation, now - EmailSendLimits.Window);

        var retryAfter = EmailSendLimits.GetRetryAfter(recent, now);
        if (retryAfter.HasValue)
        {
            _logger.LogInformation(
                "Reenvio da confirmação de e-mail recusado pelo limite para o usuário {UserId}", user.Id);
            throw new EmailSendLimitException(retryAfter.Value);
        }

        await IssueAndQueueAsync(user);
        return new ResendEmailConfirmationResponseDto { Status = ResendEmailConfirmationStatus.Sent };
    }

    public async Task<ConfirmEmailResponseDto> ConfirmAsync(string rawToken)
    {
        var token = await _userTokenService.FindAsync(rawToken, UserTokenPurpose.EmailConfirmation)
            ?? throw UserTokenException.Invalid();

        var user = await _unitOfWork.Users.GetByIdAsync(token.UserId);
        if (user == null || user.IsDeleted)
            throw UserTokenException.Invalid();

        // Um link emitido para um endereço não confirma outro
        if (!string.Equals(token.Email, user.Email, StringComparison.OrdinalIgnoreCase))
            throw UserTokenException.EmailMismatch();

        if (user.EmailConfirmedAt.HasValue)
        {
            _enforcementService.Forget(user.Id);
            return AlreadyConfirmed();
        }

        try
        {
            await _userTokenService.ConsumeAsync(token);
        }
        catch (UserTokenException ex) when (ex.Code == UserTokenException.UsedCode)
        {
            // Dois cliques no mesmo link ao mesmo tempo: o outro já confirmou
            var current = await _unitOfWork.Users.GetByIdAsync(user.Id);
            if (current?.EmailConfirmedAt.HasValue == true)
            {
                _enforcementService.Forget(user.Id);
                return AlreadyConfirmed();
            }
            throw;
        }

        // Grava só se o e-mail da conta ainda for o do token (troca no meio do caminho)
        if (!await _unitOfWork.Users.MarkEmailConfirmedAsync(user.Id, user.Email, Now))
            throw UserTokenException.EmailMismatch();

        // Desbloqueio imediato, sem novo login
        _enforcementService.Forget(user.Id);
        await _userTokenService.InvalidateAllAsync(user.Id, UserTokenPurpose.EmailConfirmation);

        _logger.LogInformation("E-mail confirmado pelo usuário {UserId}", user.Id);
        return new ConfirmEmailResponseDto { Status = ConfirmEmailStatus.Confirmed };
    }

    /// <summary>Link da página de confirmação do Web com o token.</summary>
    public string BuildConfirmationLink(string rawToken)
        => $"{_emailOptions.WebBaseUrl.TrimEnd('/')}{ConfirmPath}?token={Uri.EscapeDataString(rawToken)}";

    private async Task IssueAndQueueAsync(User user)
    {
        var rawToken = await _userTokenService.IssueAsync(
            user.Id, UserTokenPurpose.EmailConfirmation, user.Email, TokenValidity);

        await _emailOutboxService.EnqueueAsync(
            EmailType.EmailConfirmation,
            user.Id,
            user.Email,
            new Dictionary<string, string>
            {
                [EmailTemplateCatalog.Name] = user.Name,
                [EmailTemplateCatalog.Email] = user.Email,
                [EmailTemplateCatalog.Link] = BuildConfirmationLink(rawToken),
                [EmailTemplateCatalog.Validity] = TokenValidityText,
            });

        _logger.LogInformation("Confirmação de e-mail enfileirada para o usuário {UserId}", user.Id);
    }

    private static ConfirmEmailResponseDto AlreadyConfirmed()
        => new() { Status = ConfirmEmailStatus.AlreadyConfirmed };

    private DateTime Now => _timeProvider.GetUtcNow().UtcDateTime;
}
