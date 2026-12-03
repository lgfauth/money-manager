using MoneyManager.Application.Services;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Interfaces;
using Xunit;

namespace MoneyManager.Tests.Application.Services;

public class StatementImportReconciliationTests
{
    private const string AccountId = "account-1";

    private static DateTime Day(int day) => new(2026, 11, day, 0, 0, 0, DateTimeKind.Utc);

    private static Transaction Imported(string id, int day, decimal amount, string description = "PADARIA SAO JOAO",
        TransactionType type = TransactionType.Expense, string source = "statement_import", string? externalId = null,
        string accountId = AccountId, DateTime? createdAt = null) =>
        new()
        {
            Id = id,
            UserId = "user-1",
            AccountId = accountId,
            Date = Day(day),
            Amount = amount,
            Description = description,
            Type = type,
            Status = TransactionStatus.Completed,
            Source = source,
            ExternalId = externalId,
            StatementImportId = source == "statement_import" ? "imp-1" : null,
            CreatedAt = createdAt ?? Day(20)
        };

    // Valor negativo do banco é débito (despesa); positivo, crédito (receita).
    private static BankMcpTransaction Bank(int day, decimal amount, string description = "PADARIA SAO JOAO LTDA", int hour = 0) =>
        new("tx-banco", "acc-ext-1", Day(day).AddHours(hour), description, amount,
            amount < 0 ? "DEBIT" : "CREDIT", "POSTED", null, null, null);

    // --- Candidatas ---

    [Fact]
    public void IsCandidate_StatementImportWithoutExternalId_ShouldBeTrue()
    {
        // Arrange
        var imported = Imported("t-1", 10, 50m);

        // Act
        var result = StatementImportReconciliation.IsCandidate(imported, AccountId);

        // Assert
        Assert.True(result);
    }

    [Theory]
    [InlineData("manual")]
    [InlineData("bank_sync")]
    [InlineData("recurring")]
    public void IsCandidate_OtherSource_ShouldBeFalse(string source)
    {
        var other = Imported("t-1", 10, 50m, source: source);

        Assert.False(StatementImportReconciliation.IsCandidate(other, AccountId));
    }

    [Fact]
    public void IsCandidate_AlreadyReconciled_ShouldBeFalse()
    {
        var reconciled = Imported("t-1", 10, 50m, externalId: "tx-outro");

        Assert.False(StatementImportReconciliation.IsCandidate(reconciled, AccountId));
    }

    [Fact]
    public void IsCandidate_DeletedOrFromAnotherAccount_ShouldBeFalse()
    {
        var deleted = Imported("t-1", 10, 50m);
        deleted.IsDeleted = true;
        var otherAccount = Imported("t-2", 10, 50m, accountId: "account-2");

        Assert.False(StatementImportReconciliation.IsCandidate(deleted, AccountId));
        Assert.False(StatementImportReconciliation.IsCandidate(otherAccount, AccountId));
    }

    [Fact]
    public void IsCandidate_IncomingTransferToTheAccount_ShouldBeFalse()
    {
        // Transferência que só entra na conta (ToAccountId) não é lançamento da importação desta conta.
        var transfer = Imported("t-1", 10, 50m, type: TransactionType.Transfer, accountId: "account-2");
        transfer.ToAccountId = AccountId;

        Assert.False(StatementImportReconciliation.IsCandidate(transfer, AccountId));
    }

    // --- Correspondência ---

    [Fact]
    public void FindMatch_SameAmountDirectionAndDate_ShouldReturnCandidate()
    {
        // Arrange — o banco traz hora; a comparação é pela data do calendário.
        var imported = Imported("t-1", 10, 50m);

        // Act
        var match = StatementImportReconciliation.FindMatch([imported], Bank(10, -50m, hour: 15));

        // Assert
        Assert.Same(imported, match);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public void FindMatch_DateOneDayApart_ShouldReturnCandidate(int daysApart)
    {
        var imported = Imported("t-1", 10 + daysApart, 50m);

        Assert.Same(imported, StatementImportReconciliation.FindMatch([imported], Bank(10, -50m)));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(-2)]
    public void FindMatch_DateOutsideTolerance_ShouldReturnNull(int daysApart)
    {
        var imported = Imported("t-1", 10 + daysApart, 50m);

        Assert.Null(StatementImportReconciliation.FindMatch([imported], Bank(10, -50m)));
    }

    [Fact]
    public void FindMatch_DifferentAmount_ShouldReturnNull()
    {
        var imported = Imported("t-1", 10, 50m);

        Assert.Null(StatementImportReconciliation.FindMatch([imported], Bank(10, -50.01m)));
    }

    [Fact]
    public void FindMatch_OppositeDirection_ShouldReturnNull()
    {
        // Despesa importada × crédito do banco de mesmo valor e data.
        var expense = Imported("t-1", 10, 50m, type: TransactionType.Expense);
        var income = Imported("t-2", 10, 80m, type: TransactionType.Income);

        Assert.Null(StatementImportReconciliation.FindMatch([expense], Bank(10, 50m)));
        Assert.Null(StatementImportReconciliation.FindMatch([income], Bank(10, -80m)));
    }

    [Fact]
    public void FindMatch_IncomeFromBankCredit_ShouldReturnCandidate()
    {
        var income = Imported("t-1", 10, 1500m, "SALARIO EMPRESA X", TransactionType.Income);

        Assert.Same(income, StatementImportReconciliation.FindMatch([income], Bank(10, 1500m, "SALARIO EMPRESA X")));
    }

    [Fact]
    public void FindMatch_AlreadyReconciledCandidate_ShouldBeIgnored()
    {
        var reconciled = Imported("t-1", 10, 50m, externalId: "tx-outro");

        Assert.Null(StatementImportReconciliation.FindMatch([reconciled], Bank(10, -50m)));
    }

    [Fact]
    public void FindMatch_EmptyCandidates_ShouldReturnNull()
    {
        Assert.Null(StatementImportReconciliation.FindMatch([], Bank(10, -50m)));
    }

    [Fact]
    public void FindMatch_SeveralCandidates_ShouldPreferClosestDate()
    {
        var dayBefore = Imported("t-dia-anterior", 9, 50m);
        var sameDay = Imported("t-mesmo-dia", 10, 50m, "OUTRA LOJA");

        Assert.Same(sameDay, StatementImportReconciliation.FindMatch([dayBefore, sameDay], Bank(10, -50m)));
    }

    [Fact]
    public void FindMatch_SameDateCandidates_ShouldPreferSimilarDescription()
    {
        // "PIX ENVIADO JOAO" × "PIX ENVIADO MARIA": termos genéricos não tornam as descrições semelhantes.
        var maria = Imported("t-maria", 10, 50m, "PIX ENVIADO MARIA", createdAt: Day(1));
        var joao = Imported("t-joao", 10, 50m, "PIX ENVIADO JOAO", createdAt: Day(2));

        var match = StatementImportReconciliation.FindMatch([maria, joao], Bank(10, -50m, "PIX ENVIADO JOAO SILVA"));

        Assert.Same(joao, match);
    }

    [Fact]
    public void FindMatch_NoSimilarDescription_ShouldStillMatchOldestCandidate()
    {
        // A descrição só desempata: sem nenhuma semelhante, a correspondência por valor, direção e data vale.
        var newer = Imported("t-nova", 10, 50m, "LOJA A", createdAt: Day(5));
        var older = Imported("t-antiga", 10, 50m, "LOJA B", createdAt: Day(1));

        Assert.Same(older, StatementImportReconciliation.FindMatch([newer, older], Bank(10, -50m, "MERCADO Z")));
    }
}
