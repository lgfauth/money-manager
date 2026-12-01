using MoneyManager.Domain.Entities;

namespace MoneyManager.Domain.Interfaces;

/// <summary>
/// Mensagens do assistente (coleção <c>assistant_messages</c>). As consultas específicas
/// (histórico, cota do dia, custo do mês, métricas) entram junto com cada funcionalidade.
/// </summary>
public interface IAssistantMessageRepository : IRepository<AssistantMessage>
{
    /// <summary>
    /// Últimas <paramref name="limit"/> mensagens não excluídas da conversa do usuário, da mais
    /// antiga para a mais recente.
    /// </summary>
    Task<IReadOnlyList<AssistantMessage>> GetRecentByConversationAsync(string userId, string conversationId, int limit);
}
