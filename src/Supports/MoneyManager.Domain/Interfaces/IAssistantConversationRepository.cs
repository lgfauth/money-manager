using MoneyManager.Domain.Entities;

namespace MoneyManager.Domain.Interfaces;

/// <summary>
/// Conversas do assistente (coleção <c>assistant_conversations</c>). As consultas específicas
/// (lista paginada, renomear, excluir) entram junto com as rotas de conversas.
/// </summary>
public interface IAssistantConversationRepository : IRepository<AssistantConversation>
{
}
