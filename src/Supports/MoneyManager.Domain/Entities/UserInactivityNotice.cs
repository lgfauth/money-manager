using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace MoneyManager.Domain.Entities;

/// <summary>
/// Controle dos avisos de ausência de um usuário (especificação 014): um documento por usuário,
/// com a referência de inatividade do ciclo atual e as datas do lembrete e do aviso final. Quando a
/// referência atual fica posterior a <see cref="CycleAccessAt"/> (a pessoa voltou a acessar), as
/// datas gravadas são do ciclo anterior e deixam de valer; o próximo envio as reinicia no mesmo
/// update. Gravado só pelas reservas condicionais do repositório.
/// </summary>
[BsonIgnoreExtraElements]
public class UserInactivityNotice
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string Id { get; set; } = ObjectId.GenerateNewId().ToString();

    [BsonElement("userId")]
    public string UserId { get; set; } = string.Empty;

    /// <summary>
    /// Referência de inatividade do ciclo: o último acesso da presença ou, sem presença, o marco de
    /// entrada da presença em produção.
    /// </summary>
    [BsonElement("cycleAccessAt")]
    public DateTime CycleAccessAt { get; set; }

    /// <summary>Quando o lembrete do ciclo foi enfileirado; vazio se não houve.</summary>
    [BsonElement("reminderSentAt")]
    [BsonIgnoreIfNull]
    public DateTime? ReminderSentAt { get; set; }

    /// <summary>Quando o aviso final do ciclo foi enfileirado; vazio se não houve.</summary>
    [BsonElement("finalNoticeSentAt")]
    [BsonIgnoreIfNull]
    public DateTime? FinalNoticeSentAt { get; set; }

    /// <summary>
    /// A partir de quando a conta pode ser excluída: data do aviso final + prazo configurado,
    /// gravada no envio e igual à mostrada no e-mail.
    /// </summary>
    [BsonElement("deletionEligibleAt")]
    [BsonIgnoreIfNull]
    public DateTime? DeletionEligibleAt { get; set; }

    [BsonElement("createdAt")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [BsonElement("updatedAt")]
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// Se as datas gravadas valem para a referência atual: falso quando a referência é posterior a
    /// <see cref="CycleAccessAt"/>, ou seja, a pessoa voltou a acessar e começou um ciclo novo.
    /// </summary>
    public bool IsSameCycle(DateTime referenceUtc) => referenceUtc <= CycleAccessAt;
}
