using MongoDB.Driver;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Interfaces;
using MoneyManager.Infrastructure.Data;

namespace MoneyManager.Infrastructure.Repositories;

public class AssistantPromptRepository : Repository<AssistantPrompt>, IAssistantPromptRepository
{
    public const string CollectionName = "assistant_prompts";

    public AssistantPromptRepository(MongoContext context) : base(context, CollectionName) { }

    public async Task<AssistantPrompt?> GetActiveAsync()
    {
        // Sempre há uma única versão ativa; a ordenação só desempata se um dado manual quebrar a regra
        return await Collection
            .Find(Builders<AssistantPrompt>.Filter.Eq(p => p.IsActive, true))
            .SortByDescending(p => p.Version)
            .FirstOrDefaultAsync();
    }
}
