using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using MoneyManager.Domain.Enums;

namespace MoneyManager.Domain.Entities;

/// <summary>
/// Item da fila de e-mails (<c>email_outbox</c>). A API só grava o item; o Worker reserva, monta o
/// e-mail com o template atual e envia. Depois do envio (ou da falha definitiva) os valores dos
/// placeholders e os cabeçalhos extras, que podem conter link com token, são apagados; nos itens sem
/// <see cref="UserId"/> (que não são apagados com a conta), o endereço também é apagado. O MongoDB
/// remove o item 30 dias após a criação (índice TTL em <c>createdAt</c>).
/// </summary>
[BsonIgnoreExtraElements]
public class EmailOutboxItem
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string Id { get; set; } = ObjectId.GenerateNewId().ToString();

    /// <summary>
    /// Dono do e-mail; vazio só em envios que não pertencem a um usuário (envio de teste dos templates
    /// e e-mail de conta excluída por inatividade).
    /// </summary>
    [BsonElement("userId")]
    [BsonIgnoreIfNull]
    public string? UserId { get; set; }

    /// <summary>
    /// Endereço do destinatário. Nunca vai para log. Em item sem <see cref="UserId"/>, é apagado depois
    /// do envio ou da falha definitiva.
    /// </summary>
    [BsonElement("toEmail")]
    public string ToEmail { get; set; } = string.Empty;

    [BsonElement("type")]
    [BsonRepresentation(BsonType.String)]
    public EmailType Type { get; set; }

    /// <summary>Valores dos placeholders do template (ex.: <c>nome</c>, <c>link</c>), apagados após o envio.</summary>
    [BsonElement("placeholders")]
    [BsonIgnoreIfNull]
    public Dictionary<string, string>? Placeholders { get; set; } = [];

    /// <summary>
    /// Cabeçalhos extras do e-mail (ex.: <c>List-Unsubscribe</c> do lembrete de ausência). Podem
    /// conter link com token: são apagados junto com os placeholders depois do envio.
    /// </summary>
    [BsonElement("headers")]
    [BsonIgnoreIfNull]
    public Dictionary<string, string>? Headers { get; set; }

    [BsonElement("status")]
    [BsonRepresentation(BsonType.String)]
    public EmailOutboxStatus Status { get; set; } = EmailOutboxStatus.Pending;

    /// <summary>Tentativas de envio já iniciadas (somada a cada reserva pelo Worker).</summary>
    [BsonElement("attempts")]
    public int Attempts { get; set; }

    /// <summary>Quando o item pode ser reservado (agora, ou depois da espera de uma nova tentativa).</summary>
    [BsonElement("nextAttemptAt")]
    public DateTime NextAttemptAt { get; set; } = DateTime.UtcNow;

    /// <summary>Início do envio em andamento; base para devolver itens presos.</summary>
    [BsonElement("sendingStartedAt")]
    [BsonIgnoreIfNull]
    public DateTime? SendingStartedAt { get; set; }

    /// <summary>Motivo do último erro, sem dados pessoais (ex.: "Resend respondeu 503").</summary>
    [BsonElement("failureReason")]
    [BsonIgnoreIfNull]
    public string? FailureReason { get; set; }

    [BsonElement("createdAt")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [BsonElement("updatedAt")]
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    [BsonElement("sentAt")]
    [BsonIgnoreIfNull]
    public DateTime? SentAt { get; set; }
}
