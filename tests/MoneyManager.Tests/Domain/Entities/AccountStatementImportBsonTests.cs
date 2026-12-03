using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using Xunit;

namespace MoneyManager.Tests.Domain.Entities;

public class AccountStatementImportBsonTests
{
    [Fact]
    public void Serialize_ImportWithItems_ShouldRoundTripAllFields()
    {
        // Arrange
        var periodStart = new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc);
        var periodEnd = new DateTime(2026, 11, 30, 0, 0, 0, DateTimeKind.Utc);
        var import = new AccountStatementImport
        {
            UserId = "user-1",
            AccountId = ObjectId.GenerateNewId().ToString(),
            Status = StatementImportStatus.AwaitingReview,
            SourceType = StatementImportSourceType.Ofx,
            FileCount = 1,
            Statement = new StatementImportDocumentInfo
            {
                BankName = "Banco X",
                Agency = "0001",
                AccountNumber = "12345-6",
                PeriodStart = periodStart,
                PeriodEnd = periodEnd,
                OpeningBalance = 1000m,
                ClosingBalance = 1234.56m,
                ClosingBalanceDate = periodEnd
            },
            Warnings =
            [
                new StatementImportWarning { Code = StatementImportWarningCode.PeriodAlreadyImported, Message = "Período já importado", IsBlocking = false }
            ],
            Items =
            [
                new StatementImportItem
                {
                    Date = periodEnd.AddDays(-2),
                    Description = "PIX ENVIADO JOAO",
                    Amount = 50m,
                    Type = TransactionType.Expense,
                    BankTransactionId = "FIT-123",
                    Source = new StatementImportSourceReference { Sheet = "Extrato", Row = 12 },
                    CategoryHint = "Transferências",
                    CategoryId = "cat-1",
                    Confidence = 0.95m,
                    Warnings = [StatementImportWarningCode.AlreadyRegistered],
                    MatchStatus = StatementImportMatchStatus.AlreadyRegistered,
                    MatchedTransaction = new StatementImportMatchedTransaction
                    {
                        TransactionId = "tx-1",
                        Date = periodEnd.AddDays(-2),
                        Description = "Pix João",
                        Amount = 50m,
                        Type = TransactionType.Expense
                    },
                    IsSelectedByDefault = false,
                    Fingerprint = "abc"
                }
            ],
            Result = new StatementImportConfirmationResult { CreatedCount = 3, SkippedCount = 1, NetAmount = -120.5m }
        };

        // Act
        var document = import.ToBsonDocument();
        var restored = BsonSerializer.Deserialize<AccountStatementImport>(document);

        // Assert
        Assert.Equal("AwaitingReview", document["status"].AsString);
        Assert.Equal("Ofx", document["sourceType"].AsString);
        Assert.Equal("Expense", document["items"][0]["type"].AsString);
        Assert.Equal("AlreadyRegistered", document["items"][0]["matchStatus"].AsString);
        Assert.Equal("AlreadyRegistered", document["items"][0]["warnings"][0].AsString);
        Assert.Equal(StatementImportStatus.AwaitingReview, restored.Status);
        Assert.Equal(periodStart, restored.Statement!.PeriodStart);
        Assert.Equal(1234.56m, restored.Statement.ClosingBalance);
        Assert.Equal(periodEnd, restored.Statement.ClosingBalanceDate);
        Assert.False(restored.Warnings[0].IsBlocking);
        var item = Assert.Single(restored.Items);
        Assert.Equal(import.Items[0].Id, item.Id);
        Assert.Equal(TransactionType.Expense, item.Type);
        Assert.Equal("FIT-123", item.BankTransactionId);
        Assert.Equal(12, item.Source!.Row);
        Assert.Equal(StatementImportMatchStatus.AlreadyRegistered, item.MatchStatus);
        Assert.Equal("tx-1", item.MatchedTransaction!.TransactionId);
        Assert.Equal(TransactionType.Expense, item.MatchedTransaction.Type);
        Assert.False(item.IsSelectedByDefault);
        Assert.Equal(-120.5m, restored.Result!.NetAmount);
    }

    [Fact]
    public void Serialize_QueuedImportWithoutOptionalData_ShouldOmitNullFields()
    {
        // Arrange
        var import = new AccountStatementImport { UserId = "user-1", AccountId = "account-1", SourceType = StatementImportSourceType.Pdf };

        // Act
        var document = import.ToBsonDocument();

        // Assert
        Assert.Equal("Queued", document["status"].AsString);
        Assert.Equal("Pdf", document["sourceType"].AsString);
        Assert.False(document.Contains("statement"));
        Assert.False(document.Contains("errorMessage"));
        Assert.False(document.Contains("result"));
        Assert.False(document.Contains("processingStartedAt"));
        Assert.Equal(1, document["version"].AsInt32);
        Assert.False(document["isDeleted"].AsBoolean);
    }

    [Fact]
    public void Serialize_NewItem_ShouldDefaultToNewSelectedAndOmitMatch()
    {
        // Arrange
        var item = new StatementImportItem { Description = "Salário", Amount = 5000m, Type = TransactionType.Income };

        // Act
        var document = item.ToBsonDocument();

        // Assert
        Assert.Equal("New", document["matchStatus"].AsString);
        Assert.Equal("Income", document["type"].AsString);
        Assert.True(document["isSelectedByDefault"].AsBoolean);
        Assert.False(document.Contains("matchedTransaction"));
        Assert.False(document.Contains("bankTransactionId"));
        Assert.False(document.Contains("fingerprint"));
    }

    [Fact]
    public void Deserialize_ImportWithUnknownField_ShouldIgnoreIt()
    {
        // Arrange
        var document = new BsonDocument
        {
            { "_id", ObjectId.GenerateNewId() },
            { "userId", "user-1" },
            { "accountId", "account-1" },
            { "status", "Failed" },
            { "sourceType", "Images" },
            { "errorMessage", "Nenhum lançamento encontrado no extrato." },
            { "campoFuturo", "x" }
        };

        // Act
        var import = BsonSerializer.Deserialize<AccountStatementImport>(document);

        // Assert
        Assert.Equal(StatementImportStatus.Failed, import.Status);
        Assert.Equal(StatementImportSourceType.Images, import.SourceType);
        Assert.Equal("Nenhum lançamento encontrado no extrato.", import.ErrorMessage);
        Assert.Empty(import.Items);
        Assert.Empty(import.Warnings);
    }

    [Fact]
    public void Serialize_ImportFile_ShouldRoundTripContent()
    {
        // Arrange
        var file = new AccountStatementImportFile
        {
            UserId = "user-1",
            ImportId = "import-1",
            Order = 1,
            ContentType = "application/pdf",
            SizeBytes = 4,
            Content = [0x25, 0x50, 0x44, 0x46]
        };

        // Act
        var document = file.ToBsonDocument();
        var restored = BsonSerializer.Deserialize<AccountStatementImportFile>(document);

        // Assert
        Assert.Equal(BsonType.DateTime, document["createdAt"].BsonType);
        Assert.Equal("import-1", restored.ImportId);
        Assert.Equal(1, restored.Order);
        Assert.Equal(file.Content, restored.Content);
    }
}
