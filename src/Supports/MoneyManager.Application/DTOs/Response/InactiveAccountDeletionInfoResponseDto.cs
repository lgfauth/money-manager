namespace MoneyManager.Application.DTOs.Response;

/// <summary>
/// O que o Backoffice mostra para decidir a exclusão de uma conta inativa (especificação 015): a
/// situação pela regra, o volume de dados e se há conexão bancária ativa. Só contagens: nenhum dado
/// financeiro nem pessoal além do ID.
/// </summary>
public class InactiveAccountDeletionInfoResponseDto
{
    public string UserId { get; set; } = string.Empty;

    /// <summary>
    /// <c>Eligible</c>, <c>UserNotFound</c>, <c>PremiumActive</c>, <c>ReturnedAfterNotice</c>,
    /// <c>FinalNoticeNotSent</c> ou <c>GracePeriodNotOver</c>.
    /// </summary>
    public string Eligibility { get; set; } = string.Empty;

    /// <summary>A partir de quando a conta pode ser excluída, se houver aviso final no ciclo atual.</summary>
    public DateTime? DeletionEligibleAt { get; set; }

    /// <summary>Quantidade de documentos do usuário em cada coleção apagada na exclusão, na ordem de exclusão.</summary>
    public List<UserDataCollectionCountResponseDto> Collections { get; set; } = [];

    /// <summary>Soma de <see cref="Collections"/> (o próprio usuário não entra).</summary>
    public long TotalDocuments { get; set; }

    /// <summary>Conexões bancárias não desconectadas, cujo consentimento a exclusão tenta revogar.</summary>
    public int ActiveBankConnectionCount { get; set; }

    public bool HasActiveBankConnection { get; set; }
}

public class UserDataCollectionCountResponseDto
{
    public string CollectionName { get; set; } = string.Empty;
    public long Count { get; set; }
}
