using MongoDB.Driver;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Interfaces;
using MoneyManager.Infrastructure.Data;

namespace MoneyManager.Infrastructure.Repositories;

/// <summary>
/// Configurações do usuário. A preferência de lembretes de ausência é gravada só com atualizações
/// de campo (nunca substituindo o documento), para não apagar outras configurações nem ser apagada
/// pelo salvamento das demais.
/// </summary>
public class UserSettingsRepository : Repository<UserSettings>, IUserSettingsRepository
{
    public const string CollectionName = "user_settings";

    private static readonly FilterDefinitionBuilder<UserSettings> F = Builders<UserSettings>.Filter;
    private static readonly UpdateDefinitionBuilder<UserSettings> U = Builders<UserSettings>.Update;

    public UserSettingsRepository(MongoContext context) : base(context, CollectionName)
    {
    }

    public async Task<UserSettings> DisableInactivityRemindersAsync(string userId, DateTime nowUtc)
    {
        // Garante o documento com os padrões; não altera um documento que já existe
        await Collection.UpdateOneAsync(
            BuildUserFilter(userId),
            BuildInsertDefaultsUpdate(nowUtc),
            new UpdateOptions { IsUpsert = true });

        var updated = await Collection.FindOneAndUpdateAsync(
            BuildRemindersEnabledFilter(userId),
            BuildDisableRemindersUpdate(nowUtc),
            new FindOneAndUpdateOptions<UserSettings> { ReturnDocument = ReturnDocument.After });

        // Já estavam desativados: devolve o documento com a data original
        return updated ?? await Collection.Find(BuildUserFilter(userId)).FirstAsync();
    }

    public async Task<UserSettings?> EnableInactivityRemindersAsync(string userId, DateTime nowUtc)
        => await Collection.FindOneAndUpdateAsync(
            BuildUserFilter(userId),
            BuildEnableRemindersUpdate(nowUtc),
            new FindOneAndUpdateOptions<UserSettings> { ReturnDocument = ReturnDocument.After });

    /// <summary>Configurações do usuário.</summary>
    public static FilterDefinition<UserSettings> BuildUserFilter(string userId)
        => F.Eq(s => s.UserId, userId);

    /// <summary>Configurações do usuário com os lembretes ainda ativos (campo ausente ou nulo).</summary>
    public static FilterDefinition<UserSettings> BuildRemindersEnabledFilter(string userId)
        => F.Eq(s => s.UserId, userId) & F.Eq(s => s.InactivityRemindersDisabledAt, null);

    /// <summary>
    /// Padrões gravados só na criação do documento (upsert), os mesmos de
    /// <c>UserSettingsService.GetOrCreateSettingsAsync</c>; o <c>userId</c> vem do filtro.
    /// </summary>
    public static UpdateDefinition<UserSettings> BuildInsertDefaultsUpdate(DateTime nowUtc)
    {
        var defaults = new UserSettings();
        return U
            .SetOnInsert(s => s.Currency, defaults.Currency)
            .SetOnInsert(s => s.DateFormat, defaults.DateFormat)
            .SetOnInsert(s => s.MonthClosingDay, defaults.MonthClosingDay)
            .SetOnInsert(s => s.Theme, defaults.Theme)
            .SetOnInsert(s => s.PrimaryColor, defaults.PrimaryColor)
            .SetOnInsert(s => s.CreatedAt, nowUtc)
            .SetOnInsert(s => s.UpdatedAt, nowUtc);
    }

    /// <summary>Desativação: grava a data em que os lembretes foram desativados.</summary>
    public static UpdateDefinition<UserSettings> BuildDisableRemindersUpdate(DateTime nowUtc)
        => U.Set(s => s.InactivityRemindersDisabledAt, nowUtc).Set(s => s.UpdatedAt, nowUtc);

    /// <summary>Reativação: limpa a data de desativação.</summary>
    public static UpdateDefinition<UserSettings> BuildEnableRemindersUpdate(DateTime nowUtc)
        => U.Set(s => s.InactivityRemindersDisabledAt, null).Set(s => s.UpdatedAt, nowUtc);
}
