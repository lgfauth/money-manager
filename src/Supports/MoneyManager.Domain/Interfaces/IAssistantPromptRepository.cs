using MoneyManager.Domain.Entities;

namespace MoneyManager.Domain.Interfaces;

/// <summary>Versões do system prompt do assistente (coleção <c>assistant_prompts</c>).</summary>
public interface IAssistantPromptRepository : IRepository<AssistantPrompt>
{
    /// <summary>Versão ativa do prompt, ou nula se nenhuma estiver ativa.</summary>
    Task<AssistantPrompt?> GetActiveAsync();

    /// <summary>Todas as versões, da mais recente para a mais antiga.</summary>
    Task<IReadOnlyList<AssistantPrompt>> GetAllVersionsAsync();

    /// <summary>Versão pelo número, ou nula se não existir.</summary>
    Task<AssistantPrompt?> GetByVersionAsync(int version);

    /// <summary>
    /// Grava o prompt com o próximo número de versão (maior existente + 1), sem ativá-lo. O índice
    /// único de <c>version</c> resolve a corrida entre duas criações simultâneas: a perdedora tenta
    /// de novo com o número seguinte.
    /// </summary>
    Task<AssistantPrompt> AddNextVersionAsync(AssistantPrompt prompt);

    /// <summary>
    /// Ativa <paramref name="version"/> e desativa as demais. A ativação vem antes da desativação:
    /// por um instante podem existir duas ativas (e <see cref="GetActiveAsync"/> devolve a de maior
    /// número), mas nunca nenhuma, o que deixaria o assistente indisponível.
    /// </summary>
    Task ActivateAsync(int version, DateTime updatedAtUtc);
}
