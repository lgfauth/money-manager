using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using MoneyManager.Domain.Enums;

namespace MoneyManager.Domain.Entities;

/// <summary>
/// Presença do usuário: um documento por usuário com contadores e datas de acesso.
/// É gravada só por upsert atômico no repositório (login e renovação de sessão) e não guarda
/// IP, nome, e-mail, User-Agent completo nem status calculado.
/// </summary>
[BsonIgnoreExtraElements]
public class UserPresence
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string Id { get; set; } = ObjectId.GenerateNewId().ToString();

    [BsonElement("userId")]
    public string UserId { get; set; } = string.Empty;

    /// <summary>Primeiro login registrado (o cadastro conta como login); vazio se só houve renovação.</summary>
    [BsonElement("firstLoginAt")]
    public DateTime? FirstLoginAt { get; set; }

    /// <summary>Último login com e-mail e senha.</summary>
    [BsonElement("lastLoginAt")]
    public DateTime? LastLoginAt { get; set; }

    /// <summary>Último acesso: login ou renovação de sessão.</summary>
    [BsonElement("lastAccessAt")]
    public DateTime LastAccessAt { get; set; }

    /// <summary>Quantidade de logins com e-mail e senha.</summary>
    [BsonElement("loginCount")]
    public int LoginCount { get; set; }

    /// <summary>Quantidade de dias distintos com acesso, contados no horário de Brasília.</summary>
    [BsonElement("activeDaysCount")]
    public int ActiveDaysCount { get; set; }

    /// <summary>Último dia contado em <see cref="ActiveDaysCount"/>, como texto AAAA-MM-DD (Brasília).</summary>
    [BsonElement("lastActiveDay")]
    public string LastActiveDay { get; set; } = string.Empty;

    [BsonElement("lastPlatform")]
    [BsonRepresentation(BsonType.String)]
    public UserPlatform LastPlatform { get; set; } = UserPlatform.Unknown;

    [BsonElement("createdAt")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [BsonElement("updatedAt")]
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
