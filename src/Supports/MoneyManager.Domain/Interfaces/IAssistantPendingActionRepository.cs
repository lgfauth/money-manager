using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;

namespace MoneyManager.Domain.Interfaces;

/// <summary>Alterações propostas pelo assistente (coleção <c>assistant_pending_actions</c>).</summary>
public interface IAssistantPendingActionRepository : IRepository<AssistantPendingAction>
{
    /// <summary>Propostas do usuário com estes ids; ids de outro usuário ou inexistentes ficam de fora.</summary>
    Task<IReadOnlyList<AssistantPendingAction>> GetByIdsAsync(string userId, IReadOnlyCollection<string> ids);

    /// <summary>Apaga fisicamente as propostas destas conversas e devolve quantas foram apagadas (retenção).</summary>
    Task<long> DeleteByConversationIdsAsync(IReadOnlyCollection<string> conversationIds);

    /// <summary>
    /// Muda a proposta de <paramref name="from"/> para <paramref name="to"/> numa única operação
    /// atômica, só se ela for do usuário, estiver em <paramref name="from"/> e, quando
    /// <paramref name="notExpiredAtUtc"/> for informado, ainda estiver no prazo nesse instante.
    /// Devolve falso quando nada mudou (outra requisição chegou antes, prazo vencido ou outro dono).
    /// </summary>
    /// <summary>
    /// Grava a situação dos itens de um lote (<c>RecategorizeBatch</c>) do usuário, chamada depois de
    /// cada item na confirmação para o resultado não se perder se o processo parar no meio.
    /// </summary>
    Task UpdateItemsAsync(string id, string userId, IReadOnlyList<AssistantRecategorizationItem> items, DateTime updatedAtUtc);

    Task<bool> TryChangeStatusAsync(
        string id,
        string userId,
        AssistantPendingActionStatus from,
        AssistantPendingActionStatus to,
        DateTime? resolvedAtUtc,
        DateTime nowUtc,
        DateTime? notExpiredAtUtc);
}
