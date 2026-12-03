using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using MoneyManager.Domain.Enums;

namespace MoneyManager.Domain.Entities;

[BsonIgnoreExtraElements]
public class Transaction
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string Id { get; set; } = ObjectId.GenerateNewId().ToString();

    [BsonElement("userId")]
    public string UserId { get; set; } = string.Empty;

    [BsonElement("accountId")]
    public string AccountId { get; set; } = string.Empty;

    [BsonElement("categoryId")]
    public string? CategoryId { get; set; }

    [BsonElement("type")]
    public TransactionType Type { get; set; }

    [BsonElement("amount")]
    public decimal Amount { get; set; }

    [BsonElement("currency")]
    public string Currency { get; set; } = "BRL";

    [BsonElement("date")]
    public DateTime Date { get; set; }

    [BsonElement("description")]
    public string Description { get; set; } = string.Empty;

    [BsonElement("tags")]
    public List<string> Tags { get; set; } = [];

    [BsonElement("notes")]
    public string? Notes { get; set; }

    [BsonElement("toAccountId")]
    public string? ToAccountId { get; set; }

    [BsonElement("status")]
    public TransactionStatus Status { get; set; } = TransactionStatus.Pending;

    [BsonElement("createdAt")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [BsonElement("updatedAt")]
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    [BsonElement("version")]
    public int Version { get; set; } = 1;

    [BsonElement("clientRequestId")]
    public string? ClientRequestId { get; set; }

    [BsonElement("source")]
    public string Source { get; set; } = "manual"; // "manual" | "bank_sync" | "statement_import"

    [BsonElement("externalId")]
    public string? ExternalId { get; set; } // ID da transação no Banco MCP — usado para upsert/deduplicação

    [BsonElement("openBankingCategoryId")]
    [BsonIgnoreIfNull]
    public string? OpenBankingCategoryId { get; set; } // categoryId de origem do Pluggy — usado para recategorização

    // Job de importação de extrato que originou a transação (Source = "statement_import").
    [BsonElement("statementImportId")]
    [BsonIgnoreIfNull]
    public string? StatementImportId { get; set; }

    // Chave do item importado, usada para impedir que o mesmo lançamento do extrato seja importado duas vezes.
    [BsonElement("importFingerprint")]
    [BsonIgnoreIfNull]
    public string? ImportFingerprint { get; set; }

    [BsonElement("isDeleted")]
    public bool IsDeleted { get; set; }
}
