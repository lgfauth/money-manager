using MongoDB.Driver;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Interfaces;
using MoneyManager.Infrastructure.Data;

namespace MoneyManager.Infrastructure.Repositories;

public class AssistantSettingsRepository : IAssistantSettingsRepository
{
    public const string CollectionName = "assistant_settings";

    private readonly IMongoCollection<AssistantSettings> _collection;

    public AssistantSettingsRepository(MongoContext context)
    {
        _collection = context.GetCollection<AssistantSettings>(CollectionName);
    }

    public async Task<AssistantSettings?> GetAsync()
    {
        return await _collection
            .Find(Builders<AssistantSettings>.Filter.Eq(s => s.Id, AssistantSettings.SingletonId))
            .FirstOrDefaultAsync();
    }

    public async Task SaveAsync(AssistantSettings settings)
    {
        // Documento único: o identificador é sempre o fixo, qualquer que seja o valor recebido
        settings.Id = AssistantSettings.SingletonId;
        await _collection.ReplaceOneAsync(
            Builders<AssistantSettings>.Filter.Eq(s => s.Id, AssistantSettings.SingletonId),
            settings,
            new ReplaceOptions { IsUpsert = true });
    }
}
