using MongoDB.Driver;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Interfaces;
using MoneyManager.Infrastructure.Data;

namespace MoneyManager.Infrastructure.Repositories;

public class AssistantPromptRepository : Repository<AssistantPrompt>, IAssistantPromptRepository
{
    public const string CollectionName = "assistant_prompts";

    private const int MaxVersionAttempts = 3;

    public AssistantPromptRepository(MongoContext context) : base(context, CollectionName) { }

    public async Task<AssistantPrompt?> GetActiveAsync()
    {
        // Sempre há uma única versão ativa; a ordenação só desempata se um dado manual quebrar a regra
        return await Collection
            .Find(Builders<AssistantPrompt>.Filter.Eq(p => p.IsActive, true))
            .SortByDescending(p => p.Version)
            .FirstOrDefaultAsync();
    }

    public async Task<IReadOnlyList<AssistantPrompt>> GetAllVersionsAsync()
    {
        return await Collection
            .Find(Builders<AssistantPrompt>.Filter.Empty)
            .SortByDescending(p => p.Version)
            .ToListAsync();
    }

    public async Task<AssistantPrompt?> GetByVersionAsync(int version)
    {
        return await Collection
            .Find(Builders<AssistantPrompt>.Filter.Eq(p => p.Version, version))
            .FirstOrDefaultAsync();
    }

    public async Task<AssistantPrompt> AddNextVersionAsync(AssistantPrompt prompt)
    {
        for (var attempt = 1; ; attempt++)
        {
            var latest = await Collection
                .Find(Builders<AssistantPrompt>.Filter.Empty)
                .SortByDescending(p => p.Version)
                .FirstOrDefaultAsync();
            prompt.Version = (latest?.Version ?? 0) + 1;

            try
            {
                await Collection.InsertOneAsync(prompt);
                return prompt;
            }
            catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey && attempt < MaxVersionAttempts)
            {
                // Outra versão foi criada ao mesmo tempo: tenta com o próximo número
            }
        }
    }

    public async Task ActivateAsync(int version, DateTime updatedAtUtc)
    {
        await Collection.UpdateOneAsync(
            Builders<AssistantPrompt>.Filter.Eq(p => p.Version, version),
            Builders<AssistantPrompt>.Update
                .Set(p => p.IsActive, true)
                .Set(p => p.UpdatedAt, updatedAtUtc));

        await Collection.UpdateManyAsync(
            Builders<AssistantPrompt>.Filter.And(
                Builders<AssistantPrompt>.Filter.Ne(p => p.Version, version),
                Builders<AssistantPrompt>.Filter.Eq(p => p.IsActive, true)),
            Builders<AssistantPrompt>.Update
                .Set(p => p.IsActive, false)
                .Set(p => p.UpdatedAt, updatedAtUtc));
    }
}
