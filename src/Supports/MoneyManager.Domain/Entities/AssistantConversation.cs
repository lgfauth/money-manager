using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace MoneyManager.Domain.Entities;

/// <summary>
/// Conversa do usuário com o assistente financeiro. As mensagens ficam em
/// <see cref="AssistantMessage"/> (coleção <c>assistant_messages</c>).
/// </summary>
[BsonIgnoreExtraElements]
public class AssistantConversation
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string Id { get; set; } = ObjectId.GenerateNewId().ToString();

    [BsonElement("userId")]
    public string UserId { get; set; } = string.Empty;

    /// <summary>Título exibido na lista de conversas; começa com o início da primeira pergunta.</summary>
    [BsonElement("title")]
    public string Title { get; set; } = string.Empty;

    [BsonElement("lastMessageAt")]
    public DateTime LastMessageAt { get; set; } = DateTime.UtcNow;

    [BsonElement("messageCount")]
    public int MessageCount { get; set; }

    [BsonElement("isDeleted")]
    public bool IsDeleted { get; set; }

    [BsonElement("createdAt")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [BsonElement("updatedAt")]
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
