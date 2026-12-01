using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;

namespace MoneyManager.Domain.Interfaces;

/// <summary>
/// Mensagens do assistente (coleção <c>assistant_messages</c>). As consultas específicas
/// (histórico, cota do dia, custo do mês, métricas) entram junto com cada funcionalidade.
/// </summary>
/// <remarks>
/// <see cref="IRepository{T}.AddAsync"/> lança <see cref="Exceptions.AssistantQuestionInProgressException"/>
/// quando a pergunta em <see cref="AssistantMessageStatus.Processing"/> esbarra no índice único
/// parcial de "uma pergunta por vez" do usuário.
/// </remarks>
public interface IAssistantMessageRepository : IRepository<AssistantMessage>
{
    /// <summary>
    /// Últimas <paramref name="limit"/> mensagens não excluídas da conversa do usuário, da mais
    /// antiga para a mais recente.
    /// </summary>
    Task<IReadOnlyList<AssistantMessage>> GetRecentByConversationAsync(string userId, string conversationId, int limit);

    /// <summary>
    /// Quantidade de perguntas do usuário criadas em [<paramref name="fromUtc"/>, <paramref name="toUtc"/>)
    /// com um dos <paramref name="statuses"/>. Conta também as de conversas excluídas, para excluir
    /// uma conversa não devolver cota.
    /// </summary>
    Task<long> CountUserQuestionsAsync(
        string userId,
        DateTime fromUtc,
        DateTime toUtc,
        IReadOnlyCollection<AssistantMessageStatus> statuses);

    /// <summary>Soma do <c>CostUsd</c> de todas as mensagens criadas em [<paramref name="fromUtc"/>, <paramref name="toUtc"/>).</summary>
    Task<decimal> SumCostUsdAsync(DateTime fromUtc, DateTime toUtc);

    /// <summary>
    /// Marca como <see cref="AssistantMessageStatus.Error"/>, com <paramref name="errorCode"/>, as
    /// perguntas do usuário presas em <see cref="AssistantMessageStatus.Processing"/> criadas antes de
    /// <paramref name="startedBeforeUtc"/>, liberando o índice de "uma pergunta por vez". Devolve
    /// quantas foram liberadas.
    /// </summary>
    Task<long> ReleaseStaleQuestionsAsync(string userId, DateTime startedBeforeUtc, string errorCode, DateTime nowUtc);

    /// <summary>Grava (ou substitui) a avaliação de uma mensagem do usuário, sem tocar nos demais campos.</summary>
    Task SetFeedbackAsync(string messageId, string userId, AssistantFeedback feedback);
}
