using Microsoft.Extensions.Logging;
using MoneyManager.Application.DTOs.Response;
using MoneyManager.Domain.Interfaces;

namespace MoneyManager.Application.Services;

/// <summary>
/// Limpeza de dados órfãos: documentos das coleções de <see cref="UserDataCollections"/> cujo
/// userId está preenchido e não corresponde a nenhum usuário existente (sobras de exclusões de
/// conta anteriores à exclusão completa ou gravadas por processos em andamento durante a exclusão).
/// </summary>
public interface IOrphanUserDataCleanupService
{
    /// <summary>Conta os documentos órfãos por coleção, sem apagar nada.</summary>
    Task<OrphanUserDataCleanupResponseDto> SimulateAsync();

    /// <summary>Recalcula os órfãos e apaga, por coleção, só os documentos desses userIds.</summary>
    Task<OrphanUserDataCleanupResponseDto> ExecuteAsync();
}

public class OrphanUserDataCleanupService : IOrphanUserDataCleanupService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ILogger<OrphanUserDataCleanupService> _logger;

    public OrphanUserDataCleanupService(IUnitOfWork unitOfWork, ILogger<OrphanUserDataCleanupService> logger)
    {
        _unitOfWork = unitOfWork;
        _logger = logger;
    }

    public Task<OrphanUserDataCleanupResponseDto> SimulateAsync() => RunAsync(execute: false);

    public Task<OrphanUserDataCleanupResponseDto> ExecuteAsync() => RunAsync(execute: true);

    private async Task<OrphanUserDataCleanupResponseDto> RunAsync(bool execute)
    {
        // Comparação como texto: o _id do usuário (ObjectId) é guardado como texto no userId das coleções.
        // Usuários com IsDeleted continuam existindo: os dados deles não são órfãos.
        var existingUserIds = (await _unitOfWork.Users.GetAllIdsAsync()).ToHashSet(StringComparer.Ordinal);

        if (execute && existingUserIds.Count == 0)
        {
            // Proteção: sem nenhum usuário lido, todos os dados pareceriam órfãos
            throw new InvalidOperationException(
                "Nenhum usuário encontrado; a limpeza de dados órfãos foi interrompida por segurança.");
        }

        var response = new OrphanUserDataCleanupResponseDto { Executed = execute };
        var allOrphanUserIds = new HashSet<string>(StringComparer.Ordinal);

        foreach (var collection in UserDataCollections.All)
        {
            var orphanUserIds = (await collection.GetDistinctUserIdsAsync(_unitOfWork))
                .Where(id => !string.IsNullOrWhiteSpace(id) && !existingUserIds.Contains(id))
                .Distinct(StringComparer.Ordinal)
                .ToList();

            long documents = 0;
            if (orphanUserIds.Count > 0)
            {
                if (execute)
                {
                    documents = await collection.DeleteByUserIdsAsync(_unitOfWork, orphanUserIds);
                }
                else
                {
                    foreach (var userId in orphanUserIds)
                    {
                        documents += await collection.CountByUserIdAsync(_unitOfWork, userId);
                    }
                }
            }

            allOrphanUserIds.UnionWith(orphanUserIds);
            response.TotalDocuments += documents;
            response.Collections.Add(new OrphanUserDataCollectionResponseDto
            {
                CollectionName = collection.CollectionName,
                OrphanUserIds = orphanUserIds.Count,
                Documents = documents,
            });

            if (documents > 0)
            {
                _logger.LogInformation(
                    "Limpeza de dados órfãos ({Mode}): {Documents} documento(s) em {CollectionName}",
                    execute ? "execução" : "simulação",
                    documents,
                    collection.CollectionName);
            }
        }

        response.OrphanUserIds = allOrphanUserIds.Count;

        _logger.LogInformation(
            "Limpeza de dados órfãos ({Mode}) concluída: {TotalDocuments} documento(s) de {OrphanUserIds} usuário(s) inexistente(s)",
            execute ? "execução" : "simulação",
            response.TotalDocuments,
            response.OrphanUserIds);

        return response;
    }
}
