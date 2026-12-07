using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using MoneyManager.Domain.Enums;

namespace MoneyManager.Domain.Entities;

/// <summary>
/// Template editável de um tipo de e-mail (coleção <c>email_templates</c>, dados do sistema, sem
/// usuário). O identificador é o próprio tipo, então há no máximo um template por tipo. O admin
/// edita o assunto e o corpo em Markdown no Backoffice; o HTML e o texto puro são gerados a partir
/// do Markdown ao salvar e são o que o Worker usa no envio, depois de substituir os placeholders.
/// </summary>
[BsonIgnoreExtraElements]
public class EmailTemplate
{
    /// <summary>Valor de <see cref="UpdatedBy"/> nos templates padrão criados automaticamente.</summary>
    public const string SystemUser = "system";

    [BsonId]
    [BsonRepresentation(BsonType.String)]
    public EmailType Type { get; set; }

    /// <summary>Assunto, com placeholders <c>{{nome}}</c>.</summary>
    [BsonElement("subject")]
    public string Subject { get; set; } = string.Empty;

    /// <summary>Corpo editado pelo admin, em Markdown.</summary>
    [BsonElement("markdown")]
    public string Markdown { get; set; } = string.Empty;

    /// <summary>Corpo em HTML gerado a partir do Markdown (sem o cabeçalho e o rodapé fixos).</summary>
    [BsonElement("html")]
    public string Html { get; set; } = string.Empty;

    /// <summary>Corpo em texto puro gerado a partir do Markdown (sem o cabeçalho e o rodapé fixos).</summary>
    [BsonElement("text")]
    public string Text { get; set; } = string.Empty;

    [BsonElement("updatedAt")]
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>Operador do Backoffice que fez a última alteração, ou <see cref="SystemUser"/> no padrão.</summary>
    [BsonElement("updatedBy")]
    public string UpdatedBy { get; set; } = SystemUser;
}
