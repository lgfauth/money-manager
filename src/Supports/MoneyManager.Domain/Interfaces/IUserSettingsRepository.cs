using MoneyManager.Domain.Entities;

namespace MoneyManager.Domain.Interfaces;

public interface IUserSettingsRepository : IRepository<UserSettings>
{
    /// <summary>
    /// Desativa os lembretes de ausência do usuário com atualizações atômicas no banco, criando as
    /// configurações com os padrões se ainda não existirem. Se já estiverem desativados, mantém a
    /// data original. Devolve as configurações atualizadas.
    /// </summary>
    Task<UserSettings> DisableInactivityRemindersAsync(string userId, DateTime nowUtc);

    /// <summary>
    /// Reativa os lembretes de ausência do usuário. Não cria configurações: sem documento, os
    /// lembretes já estão ativos e o retorno é <c>null</c>.
    /// </summary>
    Task<UserSettings?> EnableInactivityRemindersAsync(string userId, DateTime nowUtc);
}
