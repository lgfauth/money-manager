using MoneyManager.Domain.Entities;

namespace MoneyManager.Domain.Interfaces;

/// <summary>
/// Conversas do assistente (coleção <c>assistant_conversations</c>). As alterações usam atualização
/// de campos, não substituição do documento: renomear ou excluir durante uma resposta não é
/// desfeito quando a resposta é gravada, e vice-versa.
/// </summary>
public interface IAssistantConversationRepository : IRepository<AssistantConversation>
{
    /// <summary>
    /// Página de conversas não excluídas do usuário, da mais recente (<c>lastMessageAt</c>) para a
    /// mais antiga, e o total de conversas não excluídas.
    /// </summary>
    Task<(IReadOnlyList<AssistantConversation> Items, long TotalCount)> GetPageByUserAsync(string userId, int skip, int limit);

    /// <summary>Troca o título de uma conversa não excluída do usuário. Falso se ela não existir.</summary>
    Task<bool> UpdateTitleAsync(string conversationId, string userId, string title, DateTime updatedAtUtc);

    /// <summary>Marca como excluída uma conversa não excluída do usuário. Falso se ela não existir.</summary>
    Task<bool> SoftDeleteAsync(string conversationId, string userId, DateTime updatedAtUtc);

    /// <summary>Soma <paramref name="addedMessages"/> à contagem e atualiza a data da última mensagem.</summary>
    Task RecordMessagesAsync(string conversationId, int addedMessages, DateTime lastMessageAtUtc);

    /// <summary>
    /// Ids de até <paramref name="limit"/> conversas (inclusive excluídas) cuja última mensagem é
    /// anterior a <paramref name="cutoffUtc"/>, das mais antigas para as mais recentes. Usado pela
    /// retenção.
    /// </summary>
    Task<IReadOnlyList<string>> GetIdsInactiveBeforeAsync(DateTime cutoffUtc, int limit);

    /// <summary>Apaga fisicamente as conversas com estes ids e devolve quantas foram apagadas.</summary>
    Task<long> DeleteManyByIdsAsync(IReadOnlyCollection<string> ids);
}
