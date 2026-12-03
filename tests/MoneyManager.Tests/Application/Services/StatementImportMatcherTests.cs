using MoneyManager.Application.Services;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using Xunit;

namespace MoneyManager.Tests.Application.Services;

public class StatementImportMatcherTests
{
    private const string AccountId = "account-1";
    private const string OtherAccountId = "account-2";

    private static DateTime Day(int day) => new(2026, 11, day, 0, 0, 0, DateTimeKind.Utc);

    private static StatementImportItem Item(int day, decimal amount, string description, TransactionType type = TransactionType.Expense, string? fitId = null) =>
        new() { Date = Day(day), Amount = amount, Description = description, Type = type, BankTransactionId = fitId };

    private static Transaction Tx(int day, decimal amount, string description, TransactionType type = TransactionType.Expense,
        string accountId = AccountId, string? toAccountId = null, TransactionStatus status = TransactionStatus.Completed, string? fingerprint = null) =>
        new()
        {
            UserId = "user-1",
            AccountId = accountId,
            ToAccountId = toAccountId,
            Date = Day(day),
            Amount = amount,
            Description = description,
            Type = type,
            Status = status,
            ImportFingerprint = fingerprint
        };

    // --- Já cadastrada ---

    [Fact]
    public void Apply_SameAmountDirectionDateAndSimilarDescription_ShouldBeAlreadyRegisteredWithSummary()
    {
        // Arrange
        var item = Item(10, 45.90m, "COMPRA CARTAO PADARIA SAO JOAO");
        var existing = Tx(10, 45.90m, "Padaria");

        // Act
        StatementImportMatcher.Apply(AccountId, [item], [existing]);

        // Assert
        Assert.Equal(StatementImportMatchStatus.AlreadyRegistered, item.MatchStatus);
        Assert.Contains(StatementImportWarningCode.AlreadyRegistered, item.Warnings);
        Assert.Equal(existing.Id, item.MatchedTransaction!.TransactionId);
        Assert.Equal("Padaria", item.MatchedTransaction.Description);
        Assert.Equal(Day(10), item.MatchedTransaction.Date);
        Assert.Equal(45.90m, item.MatchedTransaction.Amount);
        Assert.Equal(TransactionType.Expense, item.MatchedTransaction.Type);
    }

    // --- Possível duplicada ---

    [Fact]
    public void Apply_SameAmountWithOneDayDifference_ShouldBePossibleDuplicate()
    {
        // Arrange
        var item = Item(11, 45.90m, "PADARIA");

        // Act
        StatementImportMatcher.Apply(AccountId, [item], [Tx(10, 45.90m, "Padaria")]);

        // Assert
        Assert.Equal(StatementImportMatchStatus.PossibleDuplicate, item.MatchStatus);
        Assert.Contains(StatementImportWarningCode.PossibleDuplicate, item.Warnings);
        Assert.NotNull(item.MatchedTransaction);
    }

    [Fact]
    public void Apply_SameAmountAndDateWithDifferentDescription_ShouldBePossibleDuplicate()
    {
        // Arrange
        var item = Item(10, 80m, "PIX ENVIADO MARIA");

        // Act
        StatementImportMatcher.Apply(AccountId, [item], [Tx(10, 80m, "PIX ENVIADO JOAO")]);

        // Assert
        Assert.Equal(StatementImportMatchStatus.PossibleDuplicate, item.MatchStatus);
    }

    [Fact]
    public void Apply_TwoDaysApart_ShouldBeNew()
    {
        // Arrange
        var item = Item(12, 45.90m, "PADARIA");

        // Act
        StatementImportMatcher.Apply(AccountId, [item], [Tx(10, 45.90m, "Padaria")]);

        // Assert
        Assert.Equal(StatementImportMatchStatus.New, item.MatchStatus);
        Assert.Null(item.MatchedTransaction);
    }

    [Fact]
    public void Apply_DifferentAmount_ShouldBeNew()
    {
        // Arrange
        var item = Item(10, 45.91m, "PADARIA");

        // Act
        StatementImportMatcher.Apply(AccountId, [item], [Tx(10, 45.90m, "Padaria")]);

        // Assert
        Assert.Equal(StatementImportMatchStatus.New, item.MatchStatus);
    }

    // --- Um para um ---

    [Fact]
    public void Apply_TwoEqualItemsAgainstOneTransaction_ShouldMatchOnlyOne()
    {
        // Arrange
        var first = Item(10, 5m, "CAFE");
        var second = Item(10, 5m, "CAFE");

        // Act
        StatementImportMatcher.Apply(AccountId, [first, second], [Tx(10, 5m, "Café")]);

        // Assert
        Assert.Equal(StatementImportMatchStatus.AlreadyRegistered, first.MatchStatus);
        Assert.Equal(StatementImportMatchStatus.New, second.MatchStatus);
    }

    [Fact]
    public void Apply_ExactMatchShouldWinOverNearMatchForTheSameTransaction()
    {
        // Arrange — o item do dia 11 casaria como possível duplicada, mas o do dia 10 é a correspondência exata
        var nearItem = Item(11, 30m, "FARMACIA");
        var exactItem = Item(10, 30m, "FARMACIA");

        // Act
        StatementImportMatcher.Apply(AccountId, [nearItem, exactItem], [Tx(10, 30m, "Farmácia")]);

        // Assert
        Assert.Equal(StatementImportMatchStatus.AlreadyRegistered, exactItem.MatchStatus);
        Assert.Equal(StatementImportMatchStatus.New, nearItem.MatchStatus);
    }

    // --- Direção ---

    [Fact]
    public void Apply_DebitAgainstIncomeWithSameAmountAndDate_ShouldNotMatch()
    {
        // Arrange
        var item = Item(10, 100m, "PIX", TransactionType.Expense);

        // Act
        StatementImportMatcher.Apply(AccountId, [item], [Tx(10, 100m, "PIX", TransactionType.Income)]);

        // Assert
        Assert.Equal(StatementImportMatchStatus.New, item.MatchStatus);
    }

    [Fact]
    public void Apply_CreditAgainstExpenseWithSameAmountAndDate_ShouldNotMatch()
    {
        // Arrange
        var item = Item(10, 100m, "PIX", TransactionType.Income);

        // Act
        StatementImportMatcher.Apply(AccountId, [item], [Tx(10, 100m, "PIX", TransactionType.Expense)]);

        // Assert
        Assert.Equal(StatementImportMatchStatus.New, item.MatchStatus);
    }

    [Fact]
    public void Apply_DebitAgainstOutgoingTransfer_ShouldMatch()
    {
        // Arrange
        var item = Item(10, 500m, "TED ENVIADA POUPANCA");
        var transfer = Tx(10, 500m, "Reserva para poupança", TransactionType.Transfer, AccountId, OtherAccountId);

        // Act
        StatementImportMatcher.Apply(AccountId, [item], [transfer]);

        // Assert
        Assert.Equal(StatementImportMatchStatus.AlreadyRegistered, item.MatchStatus);
        Assert.Equal(TransactionType.Transfer, item.MatchedTransaction!.Type);
    }

    [Fact]
    public void Apply_CreditAgainstIncomingTransfer_ShouldMatch()
    {
        // Arrange — a transferência foi cadastrada na conta de origem, com esta conta como destino
        var item = Item(10, 500m, "TED RECEBIDA", TransactionType.Income);
        var transfer = Tx(10, 500m, "Transferência da corrente", TransactionType.Transfer, OtherAccountId, AccountId);

        // Act
        StatementImportMatcher.Apply(AccountId, [item], [transfer]);

        // Assert
        Assert.Equal(StatementImportMatchStatus.PossibleDuplicate, item.MatchStatus);
        Assert.Equal(transfer.Id, item.MatchedTransaction!.TransactionId);
    }

    [Fact]
    public void Apply_DebitAgainstIncomingTransfer_ShouldNotMatch()
    {
        // Arrange
        var item = Item(10, 500m, "TED", TransactionType.Expense);
        var transfer = Tx(10, 500m, "TED", TransactionType.Transfer, OtherAccountId, AccountId);

        // Act
        StatementImportMatcher.Apply(AccountId, [item], [transfer]);

        // Assert
        Assert.Equal(StatementImportMatchStatus.New, item.MatchStatus);
    }

    [Fact]
    public void Apply_TransactionOfAnotherAccount_ShouldNotMatch()
    {
        // Arrange
        var item = Item(10, 20m, "PADARIA");

        // Act
        StatementImportMatcher.Apply(AccountId, [item], [Tx(10, 20m, "Padaria", accountId: OtherAccountId)]);

        // Assert
        Assert.Equal(StatementImportMatchStatus.New, item.MatchStatus);
    }

    // --- Pagamento de fatura e recorrência ---

    [Fact]
    public void Apply_InvoicePaymentWithSystemDescription_ShouldBePossibleDuplicateWhenDescriptionDiffers()
    {
        // Arrange
        var item = Item(10, 1234.56m, "INT PAG TIT BANCO 341");
        var payment = Tx(10, 1234.56m, "Pagamento fatura Visa Platinum (2026-11)");

        // Act
        StatementImportMatcher.Apply(AccountId, [item], [payment]);

        // Assert
        Assert.Equal(StatementImportMatchStatus.PossibleDuplicate, item.MatchStatus);
    }

    [Fact]
    public void Apply_PendingRecurringTransaction_ShouldMatchNormally()
    {
        // Arrange
        var item = Item(5, 1800m, "ALUGUEL APTO");
        var recurring = Tx(5, 1800m, "Aluguel (Recorrente)", status: TransactionStatus.Pending);

        // Act
        StatementImportMatcher.Apply(AccountId, [item], [recurring]);

        // Assert
        Assert.Equal(StatementImportMatchStatus.AlreadyRegistered, item.MatchStatus);
    }

    // --- Fingerprint ---

    [Fact]
    public void AssignFingerprints_SameFitIdInAnotherFile_ShouldProduceSameFingerprint()
    {
        // Arrange
        var fromOfx = Item(10, 10m, "PADARIA", fitId: "ABC123");
        var fromOtherFile = Item(11, 99m, "OUTRA DESCRICAO", fitId: "ABC123");

        // Act
        StatementImportMatcher.AssignFingerprints(AccountId, [fromOfx]);
        StatementImportMatcher.AssignFingerprints(AccountId, [fromOtherFile]);

        // Assert
        Assert.NotNull(fromOfx.Fingerprint);
        Assert.Equal(fromOfx.Fingerprint, fromOtherFile.Fingerprint);
    }

    [Fact]
    public void AssignFingerprints_SameFitIdInAnotherAccount_ShouldDiffer()
    {
        // Arrange
        var a = Item(10, 10m, "PADARIA", fitId: "ABC123");
        var b = Item(10, 10m, "PADARIA", fitId: "ABC123");

        // Act
        StatementImportMatcher.AssignFingerprints(AccountId, [a]);
        StatementImportMatcher.AssignFingerprints(OtherAccountId, [b]);

        // Assert
        Assert.NotEqual(a.Fingerprint, b.Fingerprint);
    }

    [Fact]
    public void AssignFingerprints_IdenticalItemsWithoutFitId_ShouldGetDifferentFingerprintsByOrdinal()
    {
        // Arrange
        var first = Item(10, 5m, "CAFE");
        var second = Item(10, 5m, "Café");

        // Act
        StatementImportMatcher.AssignFingerprints(AccountId, [first, second]);

        // Assert
        Assert.NotEqual(first.Fingerprint, second.Fingerprint);
    }

    [Fact]
    public void AssignFingerprints_ItemWithFingerprint_ShouldKeepIt()
    {
        // Arrange — na confirmação o item editado mantém o fingerprint da linha original
        var item = Item(10, 5m, "CAFE");
        item.Fingerprint = "original";

        // Act
        StatementImportMatcher.AssignFingerprints(AccountId, [item]);

        // Assert
        Assert.Equal("original", item.Fingerprint);
    }

    [Fact]
    public void Apply_FingerprintAlreadyInAccount_ShouldBeAlreadyImportedEvenWithDifferentDate()
    {
        // Arrange — a transação importada antes teve a data editada pelo usuário
        var item = Item(10, 10m, "PADARIA", fitId: "ABC123");
        StatementImportMatcher.AssignFingerprints(AccountId, [item]);
        var imported = Tx(20, 12m, "Padaria editada", fingerprint: item.Fingerprint);

        // Act
        StatementImportMatcher.Apply(AccountId, [item], [imported]);

        // Assert
        Assert.Equal(StatementImportMatchStatus.AlreadyImported, item.MatchStatus);
        Assert.Contains(StatementImportWarningCode.AlreadyImported, item.Warnings);
        Assert.Equal(imported.Id, item.MatchedTransaction!.TransactionId);
    }

    // --- Itens que não entram na comparação e reaplicação ---

    [Fact]
    public void Apply_ItemWithoutDateOrAmount_ShouldStayNew()
    {
        // Arrange
        var withoutDate = new StatementImportItem { Amount = 10m, Description = "PADARIA" };
        var zero = Item(10, 0m, "PADARIA");

        // Act
        StatementImportMatcher.Apply(AccountId, [withoutDate, zero], [Tx(10, 10m, "Padaria"), Tx(10, 0m, "Padaria")]);

        // Assert
        Assert.Equal(StatementImportMatchStatus.New, withoutDate.MatchStatus);
        Assert.Equal(StatementImportMatchStatus.New, zero.MatchStatus);
    }

    [Fact]
    public void Apply_Twice_ShouldNotAccumulateWarnings()
    {
        // Arrange
        var item = Item(10, 45.90m, "PADARIA");
        var existing = Tx(10, 45.90m, "Padaria");

        // Act
        StatementImportMatcher.Apply(AccountId, [item], [existing]);
        StatementImportMatcher.Apply(AccountId, [item], [existing]);

        // Assert
        Assert.Single(item.Warnings, StatementImportWarningCode.AlreadyRegistered);
    }

    [Fact]
    public void Apply_AfterTransactionRemoved_ShouldClearPreviousMatch()
    {
        // Arrange
        var item = Item(10, 45.90m, "PADARIA");
        StatementImportMatcher.Apply(AccountId, [item], [Tx(10, 45.90m, "Padaria")]);

        // Act
        StatementImportMatcher.Apply(AccountId, [item], []);

        // Assert
        Assert.Equal(StatementImportMatchStatus.New, item.MatchStatus);
        Assert.Null(item.MatchedTransaction);
        Assert.Empty(item.Warnings);
    }

    // --- Efeito no saldo ---

    [Fact]
    public void BalanceEffect_ShouldFollowTransactionServiceRules()
    {
        // Act & Assert
        Assert.Equal(100m, StatementImportMatcher.BalanceEffect(Tx(1, 100m, "x", TransactionType.Income), AccountId));
        Assert.Equal(-100m, StatementImportMatcher.BalanceEffect(Tx(1, 100m, "x", TransactionType.Expense), AccountId));
        Assert.Equal(-100m, StatementImportMatcher.BalanceEffect(Tx(1, 100m, "x", TransactionType.Transfer, AccountId, OtherAccountId), AccountId));
        Assert.Equal(100m, StatementImportMatcher.BalanceEffect(Tx(1, 100m, "x", TransactionType.Transfer, OtherAccountId, AccountId), AccountId));
        Assert.Equal(0m, StatementImportMatcher.BalanceEffect(Tx(1, 100m, "x", accountId: OtherAccountId), AccountId));
    }
}
