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

    /// <summary>Apaga fisicamente as mensagens destas conversas e devolve quantas foram apagadas (retenção).</summary>
    Task<long> DeleteByConversationIdsAsync(IReadOnlyCollection<string> conversationIds);

    /// <summary>Grava (ou substitui) a avaliação de uma mensagem do usuário, sem tocar nos demais campos.</summary>
    Task SetFeedbackAsync(string messageId, string userId, AssistantFeedback feedback);

    /// <summary>
    /// Mensagens (perguntas e respostas, inclusive de conversas excluídas) criadas em
    /// [<paramref name="fromUtc"/>, <paramref name="toUtc"/>), para as métricas do Backoffice, até
    /// <paramref name="limit"/> documentos. Vêm sem conteúdo: sem o texto da pergunta e da resposta,
    /// sem as tabelas, sem os cartões de confirmação e sem os argumentos e o resumo das chamadas de ferramenta.
    /// </summary>
    Task<IReadOnlyList<AssistantMessage>> GetForMetricsAsync(DateTime fromUtc, DateTime toUtc, int limit);

    /// <summary>
    /// Respostas do assistente (inclusive de conversas excluídas) para o explorador do Backoffice,
    /// com os filtros combinados, da mais recente para a mais antiga (desempate pelo id, para a
    /// paginação ser estável), e o total do filtro. Vêm sem conteúdo, como em
    /// <see cref="GetForMetricsAsync"/>.
    /// </summary>
    Task<(IReadOnlyList<AssistantMessage> Items, long Total)> GetAnswersForAdminAsync(AssistantAnswerAdminFilter filter, int skip, int limit);

    /// <summary>
    /// Pergunta que originou a resposta: a última mensagem do usuário na mesma conversa criada até
    /// <paramref name="answeredAtUtc"/>.
    /// </summary>
    Task<AssistantMessage?> GetQuestionForAnswerAsync(string conversationId, string userId, DateTime answeredAtUtc);
}

/// <summary>Filtros do explorador de respostas do assistente; nulos não filtram.</summary>
public sealed class AssistantAnswerAdminFilter
{
    /// <summary>Início (inclusivo) e fim (exclusivo), em UTC.</summary>
    public DateTime? FromUtc { get; init; }
    public DateTime? ToUtc { get; init; }

    public AssistantMessageStatus? Status { get; init; }

    /// <summary>Avaliação dada; com <see cref="WithoutRating"/>, só as não avaliadas.</summary>
    public AssistantFeedbackRating? Rating { get; init; }
    public bool WithoutRating { get; init; }

    /// <summary>Nome de uma ferramenta chamada na resposta.</summary>
    public string? ToolName { get; init; }

    public string? UserId { get; init; }
}
