using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using MoneyManager.Domain.Enums;

namespace MoneyManager.Domain.Entities;

/// <summary>
/// Alteração proposta pelo assistente (coleção <c>assistant_pending_actions</c>). A ferramenta só
/// cria a proposta; a gravação acontece fora do loop do modelo, quando o usuário confirma. A
/// proposta pendente vence em <see cref="ExpiresAt"/> e é apagada pelo índice TTL; confirmadas e
/// canceladas ficam, para o cartão mostrar a situação ao reabrir a conversa.
/// </summary>
[BsonIgnoreExtraElements]
public class AssistantPendingAction
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string Id { get; set; } = ObjectId.GenerateNewId().ToString();

    [BsonElement("userId")]
    public string UserId { get; set; } = string.Empty;

    [BsonElement("conversationId")]
    public string ConversationId { get; set; } = string.Empty;

    /// <summary>Resposta do assistente que fez a proposta.</summary>
    [BsonElement("messageId")]
    public string MessageId { get; set; } = string.Empty;

    [BsonElement("type")]
    [BsonRepresentation(BsonType.String)]
    public AssistantPendingActionType Type { get; set; } = AssistantPendingActionType.Recategorize;

    /// <summary>
    /// O antes e o depois da alteração de <see cref="AssistantPendingActionType.Recategorize"/>. No
    /// lote fica com o valor padrão e não é lido: os dados estão em <see cref="Items"/>.
    /// </summary>
    [BsonElement("payload")]
    public AssistantRecategorizationPayload Payload { get; set; } = new();

    /// <summary>
    /// Transações de <see cref="AssistantPendingActionType.RecategorizeBatch"/>, cada uma com o antes,
    /// o depois e a sua situação; vazia na proposta individual.
    /// </summary>
    [BsonElement("items")]
    public List<AssistantRecategorizationItem> Items { get; set; } = [];

    /// <summary>
    /// <see cref="AssistantPendingActionStatus.Pending"/>, <see cref="AssistantPendingActionStatus.Confirmed"/>
    /// ou <see cref="AssistantPendingActionStatus.Cancelled"/>; a expiração é calculada por <see cref="ExpiresAt"/>.
    /// </summary>
    [BsonElement("status")]
    [BsonRepresentation(BsonType.String)]
    public AssistantPendingActionStatus Status { get; set; } = AssistantPendingActionStatus.Pending;

    /// <summary>Prazo para confirmar. O índice TTL apaga a proposta ainda pendente depois dele.</summary>
    [BsonElement("expiresAt")]
    public DateTime ExpiresAt { get; set; }

    /// <summary>Quando foi confirmada ou cancelada.</summary>
    [BsonElement("resolvedAt")]
    public DateTime? ResolvedAt { get; set; }

    [BsonElement("createdAt")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [BsonElement("updatedAt")]
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>Situação vista pelo usuário: pendente com o prazo vencido conta como expirada.</summary>
    public AssistantPendingActionStatus GetEffectiveStatus(DateTime nowUtc)
        => Status == AssistantPendingActionStatus.Pending && nowUtc >= ExpiresAt
            ? AssistantPendingActionStatus.Expired
            : Status;
}

/// <summary>Uma transação de uma recategorização em lote.</summary>
public class AssistantRecategorizationItem
{
    /// <summary>O antes e o depois desta transação, copiados no momento da proposta.</summary>
    [BsonElement("payload")]
    public AssistantRecategorizationPayload Payload { get; set; } = new();

    [BsonElement("status")]
    [BsonRepresentation(BsonType.String)]
    public AssistantRecategorizationItemStatus Status { get; set; } = AssistantRecategorizationItemStatus.Pending;

    /// <summary>Motivo de a transação não ter sido alterada, quando <see cref="Status"/> é <c>Failed</c>.</summary>
    [BsonElement("failureMessage")]
    public string? FailureMessage { get; set; }
}

/// <summary>
/// Antes e depois de uma recategorização. Os dados da transação são uma cópia do momento da
/// proposta, para o cartão de confirmação continuar legível mesmo depois que a proposta vencer.
/// </summary>
public class AssistantRecategorizationPayload
{
    [BsonElement("source")]
    [BsonRepresentation(BsonType.String)]
    public AssistantTransactionSource Source { get; set; }

    /// <summary>Transação de conta ou compra de cartão (qualquer parcela da compra).</summary>
    [BsonElement("transactionId")]
    public string TransactionId { get; set; } = string.Empty;

    [BsonElement("description")]
    public string Description { get; set; } = string.Empty;

    /// <summary>Data da transação ou da compra.</summary>
    [BsonElement("date")]
    public DateTime Date { get; set; }

    /// <summary>Valor da transação ou valor total da compra.</summary>
    [BsonElement("amount")]
    public decimal Amount { get; set; }

    [BsonElement("currency")]
    public string Currency { get; set; } = "BRL";

    /// <summary>Quantidade de parcelas da compra de cartão; 1 para transação de conta e compra à vista.</summary>
    [BsonElement("installments")]
    public int Installments { get; set; } = 1;

    /// <summary>Categoria no momento da proposta; nula quando a transação estava sem categoria.</summary>
    [BsonElement("fromCategoryId")]
    public string? FromCategoryId { get; set; }

    [BsonElement("fromCategoryName")]
    public string FromCategoryName { get; set; } = string.Empty;

    [BsonElement("toCategoryId")]
    public string ToCategoryId { get; set; } = string.Empty;

    [BsonElement("toCategoryName")]
    public string ToCategoryName { get; set; } = string.Empty;
}
