using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace MoneyManager.Domain.Entities;

/// <summary>
/// Versão do system prompt do assistente. Sempre existe exatamente uma versão ativa; cada
/// mensagem registra a versão usada, para comparar avaliações entre versões. Global, sem usuário.
/// </summary>
[BsonIgnoreExtraElements]
public class AssistantPrompt
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string Id { get; set; } = ObjectId.GenerateNewId().ToString();

    [BsonElement("version")]
    public int Version { get; set; }

    [BsonElement("content")]
    public string Content { get; set; } = string.Empty;

    [BsonElement("isActive")]
    public bool IsActive { get; set; }

    [BsonElement("notes")]
    public string? Notes { get; set; }

    /// <summary>Operador do Backoffice que criou a versão (ou <c>system</c> na criação inicial).</summary>
    [BsonElement("createdBy")]
    public string CreatedBy { get; set; } = string.Empty;

    [BsonElement("createdAt")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [BsonElement("updatedAt")]
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
