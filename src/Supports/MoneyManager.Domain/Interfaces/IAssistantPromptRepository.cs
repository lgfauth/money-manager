using MoneyManager.Domain.Entities;

namespace MoneyManager.Domain.Interfaces;

/// <summary>Versões do system prompt do assistente (coleção <c>assistant_prompts</c>).</summary>
public interface IAssistantPromptRepository : IRepository<AssistantPrompt>
{
    /// <summary>Versão ativa do prompt, ou nula se nenhuma estiver ativa.</summary>
    Task<AssistantPrompt?> GetActiveAsync();
}
