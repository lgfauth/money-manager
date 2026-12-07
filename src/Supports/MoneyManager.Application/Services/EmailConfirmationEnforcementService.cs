using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using MoneyManager.Domain.Interfaces;

namespace MoneyManager.Application.Services;

/// <summary>Seção <c>EmailConfirmation</c> da configuração da API Operacional.</summary>
public sealed class EmailConfirmationEnforcementOptions
{
    public const string SectionName = "EmailConfirmation";

    /// <summary>
    /// Bloqueia quem passou do prazo sem confirmar o e-mail (variável
    /// <c>EmailConfirmation__EnforceAfterDeadline</c>). Desligado por padrão: só ligar depois de o
    /// envio de e-mails pelo domínio estar funcionando, senão usuários novos ficam sem como confirmar.
    /// </summary>
    public bool EnforceAfterDeadline { get; set; }
}

/// <summary>
/// Decide se o usuário está bloqueado por não ter confirmado o e-mail no prazo (cadastro ou troca de
/// e-mail + 7 dias). Usuários sem prazo (anteriores à confirmação de e-mail) nunca são bloqueados.
/// A situação fica em cache por <see cref="EmailConfirmationEnforcementService.CacheDuration"/> por
/// usuário (no máximo uma consulta por minuto por usuário ativo); a confirmação, a troca de e-mail e a
/// redefinição de senha removem a entrada, então o desbloqueio vale na próxima requisição.
/// O cache é da instância, como o <see cref="TokenBlacklistService"/>.
/// </summary>
public interface IEmailConfirmationEnforcementService
{
    /// <summary>Interruptor <see cref="EmailConfirmationEnforcementOptions.EnforceAfterDeadline"/>.</summary>
    bool IsEnabled { get; }

    /// <summary>
    /// <c>true</c> com o interruptor ligado, prazo vencido e e-mail não confirmado. Uma falha na
    /// consulta não bloqueia (fica no log e não vai para o cache).
    /// </summary>
    Task<bool> IsBlockedAsync(string userId);

    /// <summary>Remove a situação do usuário do cache (e-mail confirmado ou trocado).</summary>
    void Forget(string userId);
}

public class EmailConfirmationEnforcementService : IEmailConfirmationEnforcementService
{
    /// <summary>Código do erro 403 devolvido às requisições bloqueadas.</summary>
    public const string BlockedErrorCode = "email_not_confirmed";

    /// <summary>Mensagem do erro 403 devolvido às requisições bloqueadas.</summary>
    public const string BlockedMessage = "Confirme seu e-mail para continuar usando o MoneyManager.";

    public static readonly TimeSpan CacheDuration = TimeSpan.FromSeconds(60);

    private readonly IUnitOfWork _unitOfWork;
    private readonly IMemoryCache _cache;
    private readonly EmailConfirmationEnforcementOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<EmailConfirmationEnforcementService> _logger;

    public EmailConfirmationEnforcementService(
        IUnitOfWork unitOfWork,
        IMemoryCache cache,
        EmailConfirmationEnforcementOptions options,
        TimeProvider timeProvider,
        ILogger<EmailConfirmationEnforcementService> logger)
    {
        _unitOfWork = unitOfWork;
        _cache = cache;
        _options = options;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public bool IsEnabled => _options.EnforceAfterDeadline;

    public async Task<bool> IsBlockedAsync(string userId)
    {
        if (!IsEnabled || string.IsNullOrEmpty(userId))
            return false;

        if (!_cache.TryGetValue(CacheKey(userId), out ConfirmationState? state) || state is null)
        {
            try
            {
                state = await LoadStateAsync(userId);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(
                    "Falha ao verificar a confirmação de e-mail do usuário {UserId}; a requisição segue sem bloqueio: {ErrorType}",
                    userId, ex.GetType().Name);
                return false;
            }

            _cache.Set(CacheKey(userId), state, CacheDuration);
        }

        return state.BlockAfter.HasValue && _timeProvider.GetUtcNow().UtcDateTime >= state.BlockAfter.Value;
    }

    public void Forget(string userId)
    {
        if (!string.IsNullOrEmpty(userId))
            _cache.Remove(CacheKey(userId));
    }

    private async Task<ConfirmationState> LoadStateAsync(string userId)
    {
        var user = await _unitOfWork.Users.GetByIdAsync(userId);

        // Confirmado, sem prazo (usuário antigo), excluído ou inexistente: nunca bloqueia por aqui
        var blockAfter = user is { IsDeleted: false, EmailConfirmedAt: null }
            ? user.EmailConfirmationDeadline
            : null;

        return new ConfirmationState(blockAfter);
    }

    private static string CacheKey(string userId) => $"email-confirmation:{userId}";

    /// <summary>Guarda o prazo (e não a decisão) para o bloqueio começar na hora certa mesmo em cache.</summary>
    private sealed record ConfirmationState(DateTime? BlockAfter);
}
