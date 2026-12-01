using MoneyManager.Application.DTOs.Response;

namespace MoneyManager.Application.Services.Assistant;

/// <summary>
/// Destino dos eventos de uma resposta em streaming. A API Operacional o implementa com SSE; os
/// testes, com uma lista. Até <see cref="OpenAsync"/>, recusas viram exceção (status HTTP); depois
/// dele, toda falha vira <see cref="AssistantErrorEvent"/>.
/// </summary>
public interface IAssistantEventWriter
{
    /// <summary>
    /// Abre o stream. Chamado uma vez, depois de todas as verificações de acesso e da gravação da
    /// pergunta, e antes da primeira chamada ao modelo.
    /// </summary>
    Task OpenAsync(CancellationToken cancellationToken);

    /// <summary>Envia um evento ao cliente.</summary>
    Task WriteAsync(AssistantStreamEvent streamEvent, CancellationToken cancellationToken);
}
