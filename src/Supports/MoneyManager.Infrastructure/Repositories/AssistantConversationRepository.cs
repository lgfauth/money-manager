using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Interfaces;
using MoneyManager.Infrastructure.Data;

namespace MoneyManager.Infrastructure.Repositories;

public class AssistantConversationRepository : Repository<AssistantConversation>, IAssistantConversationRepository
{
    public const string CollectionName = "assistant_conversations";

    public AssistantConversationRepository(MongoContext context) : base(context, CollectionName) { }
}
