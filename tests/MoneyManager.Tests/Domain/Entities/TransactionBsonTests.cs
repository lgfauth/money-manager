using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using Xunit;

namespace MoneyManager.Tests.Domain.Entities;

public class TransactionBsonTests
{
    [Fact]
    public void Deserialize_LegacyDocumentWithoutImportFields_ShouldLeaveThemNull()
    {
        // Arrange — documento gravado antes da importação de extrato
        var document = new BsonDocument
        {
            { "_id", ObjectId.GenerateNewId() },
            { "userId", "user-1" },
            { "accountId", "account-1" },
            { "type", 1 },
            { "amount", new BsonDecimal128(25.9m) },
            { "date", new DateTime(2026, 11, 20, 0, 0, 0, DateTimeKind.Utc) },
            { "description", "Padaria" },
            { "source", "manual" }
        };

        // Act
        var transaction = BsonSerializer.Deserialize<Transaction>(document);

        // Assert
        Assert.Equal(TransactionType.Expense, transaction.Type);
        Assert.Null(transaction.StatementImportId);
        Assert.Null(transaction.ImportFingerprint);
    }

    [Fact]
    public void Serialize_ManualTransaction_ShouldOmitImportFields()
    {
        // Arrange
        var transaction = new Transaction { UserId = "user-1", AccountId = "account-1", Description = "Mercado" };

        // Act
        var document = transaction.ToBsonDocument();

        // Assert
        Assert.False(document.Contains("statementImportId"));
        Assert.False(document.Contains("importFingerprint"));
    }

    [Fact]
    public void Serialize_ImportedTransaction_ShouldRoundTripImportFields()
    {
        // Arrange
        var transaction = new Transaction
        {
            UserId = "user-1",
            AccountId = "account-1",
            Description = "PIX RECEBIDO",
            Source = "statement_import",
            StatementImportId = "import-1",
            ImportFingerprint = "fp-1"
        };

        // Act
        var document = transaction.ToBsonDocument();
        var restored = BsonSerializer.Deserialize<Transaction>(document);

        // Assert
        Assert.Equal("import-1", document["statementImportId"].AsString);
        Assert.Equal("fp-1", document["importFingerprint"].AsString);
        Assert.Equal("statement_import", restored.Source);
        Assert.Equal("import-1", restored.StatementImportId);
        Assert.Equal("fp-1", restored.ImportFingerprint);
    }
}
