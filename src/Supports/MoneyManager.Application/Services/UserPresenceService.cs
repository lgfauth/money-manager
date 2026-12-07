using Microsoft.Extensions.Logging;
using MoneyManager.Application.Services.Assistant;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Interfaces;

namespace MoneyManager.Application.Services;

/// <summary>
/// Registra a presença do usuário (login e renovação de sessão) para a página de uso do
/// Backoffice e para os avisos de ausência.
/// Exceção consciente à regra de erros por exceção: falhar ao gravar a presença nunca pode
/// impedir o acesso, então os métodos não propagam erros; só registram um aviso no log.
/// </summary>
public interface IUserPresenceService
{
    /// <summary>Registra um login com e-mail e senha (inclui o login automático do cadastro).</summary>
    Task RecordLoginAsync(string userId, string? userAgent);

    /// <summary>Registra uma renovação de sessão, sem contar login.</summary>
    Task RecordSessionRefreshAsync(string userId, string? userAgent);
}

public class UserPresenceService : IUserPresenceService
{
    // Trechos do User-Agent que indicam celular ou tablet; verificados antes dos de computador
    // porque o User-Agent do Android também traz "Linux"
    private static readonly string[] MobileMarkers =
        ["Mobi", "Android", "iPhone", "iPad", "iPod", "Windows Phone", "BlackBerry", "Opera Mini"];

    private static readonly string[] DesktopMarkers =
        ["Windows NT", "Macintosh", "Mac OS X", "X11", "Linux", "CrOS"];

    private readonly IUnitOfWork _unitOfWork;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<UserPresenceService> _logger;

    public UserPresenceService(IUnitOfWork unitOfWork, TimeProvider timeProvider, ILogger<UserPresenceService> logger)
    {
        _unitOfWork = unitOfWork;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public Task RecordLoginAsync(string userId, string? userAgent)
        => RecordAsync(userId, userAgent, (repository, now, day, platform) =>
            repository.RecordLoginAsync(userId, now, day, platform));

    public Task RecordSessionRefreshAsync(string userId, string? userAgent)
        => RecordAsync(userId, userAgent, (repository, now, day, platform) =>
            repository.RecordSessionRefreshAsync(userId, now, day, platform));

    /// <summary>
    /// Plataforma do acesso a partir do User-Agent, que não é guardado: celular ou tablet,
    /// computador ou desconhecida (ausente ou não reconhecido).
    /// </summary>
    public static UserPlatform DetectPlatform(string? userAgent)
    {
        if (string.IsNullOrWhiteSpace(userAgent))
        {
            return UserPlatform.Unknown;
        }

        if (MobileMarkers.Any(marker => userAgent.Contains(marker, StringComparison.OrdinalIgnoreCase)))
        {
            return UserPlatform.Mobile;
        }

        return DesktopMarkers.Any(marker => userAgent.Contains(marker, StringComparison.OrdinalIgnoreCase))
            ? UserPlatform.Desktop
            : UserPlatform.Unknown;
    }

    /// <summary>Dia de Brasília do instante, no formato AAAA-MM-DD usado na contagem de dias ativos.</summary>
    public static string ActiveDayOf(DateTimeOffset now)
        => AssistantCalendar.Today(now).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    private async Task RecordAsync(
        string userId,
        string? userAgent,
        Func<IUserPresenceRepository, DateTime, string, UserPlatform, Task> record)
    {
        try
        {
            var now = _timeProvider.GetUtcNow();
            await record(_unitOfWork.UserPresences, now.UtcDateTime, ActiveDayOf(now), DetectPlatform(userAgent));
        }
        catch (Exception ex)
        {
            // Só o ID e o tipo do erro: a mensagem do MongoDB pode trazer valores do documento
            _logger.LogWarning(
                "Presença não registrada para o usuário {UserId}: {ErrorType}",
                userId,
                ex.GetType().Name);
        }
    }
}
