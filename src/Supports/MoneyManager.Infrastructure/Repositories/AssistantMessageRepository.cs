using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Interfaces;
using MoneyManager.Infrastructure.Data;

namespace MoneyManager.Infrastructure.Repositories;

public class AssistantMessageRepository : Repository<AssistantMessage>, IAssistantMessageRepository
{
    public const string CollectionName = "assistant_messages";

    public AssistantMessageRepository(MongoContext context) : base(context, CollectionName) { }
}
