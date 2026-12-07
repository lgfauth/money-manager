using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using MoneyManager.Domain.Enums;

namespace MoneyManager.Domain.Entities;

/// <summary>
/// Token de uso único enviado por e-mail (coleção <c>user_tokens</c>). Só o hash SHA-256 fica no
/// banco; o token em texto claro aparece apenas no link do e-mail. Invalidar não apaga o documento:
/// marca <see cref="InvalidatedAt"/>. O MongoDB remove o documento algum tempo depois de
/// <see cref="ExpiresAt"/> (índice TTL), para que um link vencido ainda seja reconhecido como vencido.
/// </summary>
[BsonIgnoreExtraElements]
public class UserToken
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string Id { get; set; } = ObjectId.GenerateNewId().ToString();

    [BsonElement("userId")]
    public string UserId { get; set; } = string.Empty;

    [BsonElement("purpose")]
    [BsonRepresentation(BsonType.String)]
    public UserTokenPurpose Purpose { get; set; }

    /// <summary>Hash SHA-256 (hexadecimal minúsculo) do token enviado no link.</summary>
    [BsonElement("tokenHash")]
    public string TokenHash { get; set; } = string.Empty;

    /// <summary>Endereço para o qual o token foi emitido; um token não vale para outro endereço.</summary>
    [BsonElement("email")]
    public string Email { get; set; } = string.Empty;

    [BsonElement("expiresAt")]
    public DateTime ExpiresAt { get; set; }

    [BsonElement("usedAt")]
    [BsonIgnoreIfNull]
    public DateTime? UsedAt { get; set; }

    /// <summary>Quando o token deixou de valer por causa de um novo envio, da troca de e-mail ou do uso de outro token.</summary>
    [BsonElement("invalidatedAt")]
    [BsonIgnoreIfNull]
    public DateTime? InvalidatedAt { get; set; }

    [BsonElement("createdAt")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
