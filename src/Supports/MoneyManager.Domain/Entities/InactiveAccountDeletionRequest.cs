using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using MoneyManager.Domain.Enums;

namespace MoneyManager.Domain.Entities;

/// <summary>
/// Pedido de exclusão de uma conta inativa feito pelo admin (<c>inactive_account_deletion_requests</c>,
/// especificação 015). O Backoffice grava o pedido e o Worker o executa. É também o registro do
/// resultado: guarda só o ID do usuário, nunca e-mail ou nome, e não é apagado com a conta.
/// Um índice único parcial em <c>userId</c> sobre os pedidos ativos (<see cref="IsActive"/>) impede
/// dois pedidos <c>Pending</c> ou <c>Processing</c> para o mesmo usuário.
/// </summary>
[BsonIgnoreExtraElements]
public class InactiveAccountDeletionRequest
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string Id { get; set; } = ObjectId.GenerateNewId().ToString();

    /// <summary>Conta a excluir.</summary>
    [BsonElement("userId")]
    public string UserId { get; set; } = string.Empty;

    /// <summary>Admin que pediu a exclusão (login do Backoffice).</summary>
    [BsonElement("requestedBy")]
    public string RequestedBy { get; set; } = string.Empty;

    /// <summary>Motivo informado pelo admin.</summary>
    [BsonElement("reason")]
    public string Reason { get; set; } = string.Empty;

    [BsonElement("status")]
    [BsonRepresentation(BsonType.String)]
    public InactiveAccountDeletionRequestStatus Status { get; set; } = InactiveAccountDeletionRequestStatus.Pending;

    /// <summary>
    /// Verdadeiro enquanto o pedido está <c>Pending</c> ou <c>Processing</c>; base do índice único
    /// parcial que permite um só pedido ativo por usuário.
    /// </summary>
    [BsonElement("isActive")]
    public bool IsActive { get; set; } = true;

    /// <summary>Código da regra de elegibilidade que cancelou o pedido (ex.: <c>ReturnedAfterNotice</c>).</summary>
    [BsonElement("cancelReason")]
    [BsonIgnoreIfNull]
    public string? CancelReason { get; set; }

    /// <summary>Só o tipo da exceção que fez o pedido falhar, sem mensagem.</summary>
    [BsonElement("errorType")]
    [BsonIgnoreIfNull]
    public string? ErrorType { get; set; }

    /// <summary>Execuções iniciadas (somada a cada reserva pelo Worker).</summary>
    [BsonElement("attempts")]
    public int Attempts { get; set; }

    /// <summary>Documentos apagados por coleção, na conclusão.</summary>
    [BsonElement("deletedCounts")]
    [BsonIgnoreIfNull]
    public Dictionary<string, long>? DeletedCounts { get; set; }

    /// <summary>Total de documentos apagados (sem contar o usuário), na conclusão.</summary>
    [BsonElement("totalDeleted")]
    [BsonIgnoreIfNull]
    public long? TotalDeleted { get; set; }

    /// <summary>
    /// Quando o e-mail de conta excluída foi enfileirado por este pedido; impede que uma nova
    /// execução, ou um novo pedido no mesmo ciclo de inatividade, envie outro.
    /// </summary>
    [BsonElement("deletedEmailQueuedAt")]
    [BsonIgnoreIfNull]
    public DateTime? DeletedEmailQueuedAt { get; set; }

    [BsonElement("requestedAt")]
    public DateTime RequestedAt { get; set; } = DateTime.UtcNow;

    /// <summary>Início da execução em andamento; base para devolver pedidos presos.</summary>
    [BsonElement("startedAt")]
    [BsonIgnoreIfNull]
    public DateTime? StartedAt { get; set; }

    /// <summary>Quando o pedido foi concluído, cancelado ou falhou.</summary>
    [BsonElement("finishedAt")]
    [BsonIgnoreIfNull]
    public DateTime? FinishedAt { get; set; }

    [BsonElement("updatedAt")]
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
