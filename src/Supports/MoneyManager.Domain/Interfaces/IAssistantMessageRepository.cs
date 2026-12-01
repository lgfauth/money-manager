using MoneyManager.Domain.Entities;

namespace MoneyManager.Domain.Interfaces;

/// <summary>
/// Mensagens do assistente (coleção <c>assistant_messages</c>). As consultas específicas
/// (histórico, cota do dia, custo do mês, métricas) entram junto com cada funcionalidade.
/// </summary>
public interface IAssistantMessageRepository : IRepository<AssistantMessage>
{
}
