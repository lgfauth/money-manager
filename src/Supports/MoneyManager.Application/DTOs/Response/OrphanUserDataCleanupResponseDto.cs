namespace MoneyManager.Application.DTOs.Response;

/// <summary>
/// Resultado da simulação ou da execução da limpeza de dados órfãos (documentos cujo
/// userId não corresponde a nenhum usuário existente).
/// </summary>
public sealed class OrphanUserDataCleanupResponseDto
{
    /// <summary>false na simulação (nada apagado); true na execução.</summary>
    public bool Executed { get; set; }

    /// <summary>Total de documentos órfãos encontrados (simulação) ou apagados (execução).</summary>
    public long TotalDocuments { get; set; }

    /// <summary>Quantidade de identificadores de usuário inexistentes, somando todas as coleções sem repetição.</summary>
    public int OrphanUserIds { get; set; }

    public List<OrphanUserDataCollectionResponseDto> Collections { get; set; } = new();
}

public sealed class OrphanUserDataCollectionResponseDto
{
    public string CollectionName { get; set; } = string.Empty;

    /// <summary>Identificadores de usuário inexistentes encontrados na coleção.</summary>
    public int OrphanUserIds { get; set; }

    /// <summary>Documentos órfãos encontrados (simulação) ou apagados (execução).</summary>
    public long Documents { get; set; }
}
