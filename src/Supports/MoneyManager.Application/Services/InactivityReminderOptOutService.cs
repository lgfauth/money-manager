using Microsoft.Extensions.Logging;
using MoneyManager.Application.DTOs.Response;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Exceptions;
using MoneyManager.Domain.Interfaces;

namespace MoneyManager.Application.Services;

/// <summary>
/// Desativação dos lembretes de ausência sem login, pelo token do link do lembrete (especificação
/// 014): pela página do Web ou pelo cancelamento em um clique do cliente de e-mail
/// (<c>List-Unsubscribe-Post</c>). O token não é consumido: o mesmo link funciona mais de uma vez
/// enquanto válido. Logs só com o ID do usuário, nunca com o token ou o e-mail.
/// </summary>
public interface IInactivityReminderOptOutService
{
    /// <summary>
    /// Desativa os lembretes do dono do token. Lança <see cref="UserTokenException"/> para token
    /// desconhecido, de outra finalidade, invalidado, vencido ou de usuário que não existe mais.
    /// Repetir mantém a data original.
    /// </summary>
    Task<InactivityRemindersResponseDto> OptOutByTokenAsync(string rawToken);

    /// <summary>
    /// Mesma desativação, para o clique único: não lança exceção por token recusado e devolve se
    /// desativou.
    /// </summary>
    Task<bool> TryOptOutByTokenAsync(string? rawToken);
}

public class InactivityReminderOptOutService : IInactivityReminderOptOutService
{
    /// <summary>Validade do link de desativação enviado no lembrete.</summary>
    public static readonly TimeSpan TokenValidity = TimeSpan.FromDays(90);

    /// <summary>Página do Web que desativa os lembretes pelo token do link.</summary>
    public const string OptOutPagePath = "/email-preferences/opt-out";

    /// <summary>Link da página de desativação no Web, com o token.</summary>
    public static string BuildOptOutPageLink(string webBaseUrl, string rawToken)
        => $"{webBaseUrl.TrimEnd('/')}{OptOutPagePath}?token={Uri.EscapeDataString(rawToken)}";

    /// <summary>Rota da API Operacional para o cancelamento em um clique (RFC 8058).</summary>
    public const string OneClickPath = "/api/email-preferences/inactivity-reminders/one-click";

    public const string ListUnsubscribeHeader = "List-Unsubscribe";
    public const string ListUnsubscribePostHeader = "List-Unsubscribe-Post";
    public const string ListUnsubscribePostValue = "List-Unsubscribe=One-Click";

    /// <summary>Link do cancelamento em um clique na API Operacional, com o token.</summary>
    public static string BuildOneClickLink(string apiBaseUrl, string rawToken)
        => $"{apiBaseUrl.TrimEnd('/')}{OneClickPath}?token={Uri.EscapeDataString(rawToken)}";

    /// <summary>
    /// Cabeçalhos do lembrete para o cancelamento em um clique pedido por Gmail e Yahoo:
    /// <c>List-Unsubscribe</c> com o link da API e <c>List-Unsubscribe-Post</c>.
    /// </summary>
    public static IReadOnlyDictionary<string, string> BuildUnsubscribeHeaders(string apiBaseUrl, string rawToken)
        => new Dictionary<string, string>
        {
            [ListUnsubscribeHeader] = $"<{BuildOneClickLink(apiBaseUrl, rawToken)}>",
            [ListUnsubscribePostHeader] = ListUnsubscribePostValue,
        };

    private readonly IUnitOfWork _unitOfWork;
    private readonly IUserTokenService _userTokenService;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<InactivityReminderOptOutService> _logger;

    public InactivityReminderOptOutService(
        IUnitOfWork unitOfWork,
        IUserTokenService userTokenService,
        TimeProvider timeProvider,
        ILogger<InactivityReminderOptOutService> logger)
    {
        _unitOfWork = unitOfWork;
        _userTokenService = userTokenService;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<InactivityRemindersResponseDto> OptOutByTokenAsync(string rawToken)
    {
        var token = await _userTokenService.ValidateReusableAsync(rawToken, UserTokenPurpose.InactivityReminderOptOut);

        // Conta excluída: o link não vale mais (no fluxo LGPD o token também é apagado)
        var user = await _unitOfWork.Users.GetByIdAsync(token.UserId);
        if (user is null || user.IsDeleted)
            throw UserTokenException.Invalid();

        var settings = await _unitOfWork.UserSettings.DisableInactivityRemindersAsync(
            token.UserId, _timeProvider.GetUtcNow().UtcDateTime);

        _logger.LogInformation("Lembretes de ausência desativados pelo link do e-mail para o usuário {UserId}", token.UserId);
        return UserSettingsService.ToInactivityRemindersResponse(settings);
    }

    public async Task<bool> TryOptOutByTokenAsync(string? rawToken)
    {
        if (string.IsNullOrWhiteSpace(rawToken))
            return false;

        try
        {
            await OptOutByTokenAsync(rawToken);
            return true;
        }
        catch (UserTokenException ex)
        {
            _logger.LogInformation("Cancelamento em um clique recusado: {Code}", ex.Code);
            return false;
        }
    }
}
