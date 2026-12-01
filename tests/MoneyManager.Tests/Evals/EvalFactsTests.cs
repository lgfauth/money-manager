using MoneyManager.Assistant.Evals.Cases;
using MoneyManager.Assistant.Evals.Seed;
using MoneyManager.Domain.Enums;
using Xunit;

namespace MoneyManager.Tests.Evals;

public class EvalFactsTests
{
    private static readonly EvalSeedData Seed = EvalSeed.Build();
    private static readonly EvalFacts Facts = new(Seed);

    private static decimal Money(EvalFact fact) => Facts.Compute(fact).Money!.Value;

    [Fact]
    public void Expenses_ShouldLeaveOutTransfersAndInvoicePayments()
    {
        // Arrange: no período inteiro da seed
        var all = new EvalFact { Kind = "expenses", Start = "2026-08-01", End = "2026-11-30" };

        // Act
        var transfers = Money(new EvalFact { Kind = "expenses", Start = "2026-08-01", End = "2026-11-30", Text = "Transferência" });
        var payments = Money(new EvalFact { Kind = "expenses", Start = "2026-08-01", End = "2026-11-30", Text = "Pagamento fatura" });

        // Assert
        Assert.Equal(0m, transfers);
        Assert.Equal(0m, payments);
        Assert.True(Seed.Transactions.Any(transaction => transaction.Type == TransactionType.Transfer));
        Assert.True(Seed.Invoices.Any(invoice => invoice.PaymentTransactionId is not null));
        Assert.True(Money(all) > 0);
    }

    [Fact]
    public void Expenses_ShouldEndThePeriodToday()
    {
        // Arrange: a parcela de novembro da geladeira cai em 28/11, depois de hoje (18/11)
        var november = new EvalFact { Kind = "expenses", Start = "2026-11-01", End = "2026-11-30", Text = "geladeira" };
        var october = new EvalFact { Kind = "expenses", Start = "2026-10-01", End = "2026-10-31", Text = "geladeira" };

        // Act & Assert
        Assert.Equal(0m, Money(november));
        Assert.Equal(659.80m, Money(october));
    }

    [Fact]
    public void Expenses_ShouldCountEachInstallmentInItsOwnMonth()
    {
        // Arrange: notebook de 10 parcelas comprado em 12/09
        var september = new EvalFact { Kind = "expenses", Start = "2026-09-01", End = "2026-09-30", Text = "notebook" };
        var november = new EvalFact { Kind = "expenses", Start = "2026-11-01", End = "2026-11-30", Text = "notebook" };

        // Act & Assert
        Assert.Equal(499.90m, Money(september));
        Assert.Equal(499.90m, Money(november));
        Assert.Equal(499.90m, Money(new EvalFact { Kind = "installmentAmount", Text = "notebook" }));
    }

    [Fact]
    public void Expenses_ShouldFilterByCategoryAndSourceIgnoringAccents()
    {
        // Arrange
        var health = new EvalFact { Kind = "expenses", Start = "2026-08-01", End = "2026-10-31", Category = "saude" };
        var cardOnly = new EvalFact { Kind = "expenses", Start = "2026-11-01", End = "2026-11-30", Source = "cartao" };
        var accountOnly = new EvalFact { Kind = "expenses", Start = "2026-11-01", End = "2026-11-30", Source = "conta" };
        var total = new EvalFact { Kind = "expenses", Start = "2026-11-01", End = "2026-11-30" };

        // Act & Assert: Smart Fit (3 × 119,90) mais farmácia
        Assert.True(Money(health) > 3 * 119.90m);
        Assert.Equal(Money(total), Money(cardOnly) + Money(accountOnly));
    }

    [Fact]
    public void Incomes_ShouldSumSalaryAndFreelance()
    {
        // Arrange
        var october = new EvalFact { Kind = "incomes", Start = "2026-10-01", End = "2026-10-31" };

        // Act & Assert
        Assert.Equal(8500.00m + 1200.00m, Money(october));
    }

    [Fact]
    public void Balances_ShouldComeFromTheAccounts()
    {
        // Act & Assert
        Assert.Equal(4732.18m + 15300.00m + 182.50m, Money(new EvalFact { Kind = "balanceTotal" }));
        Assert.Equal(15300.00m, Money(new EvalFact { Kind = "balance", Account = "Poupança BB" }));
    }

    [Fact]
    public void Invoice_WithoutReferenceMonth_ShouldBeTheOpenOne()
    {
        // Arrange
        var nubank = Seed.Cards.Single(card => card.Name == "Nubank");
        var open = Seed.Invoices.Single(invoice => invoice.CreditCardId == nubank.Id && invoice.Status == InvoiceStatus.Open);

        // Act
        var amount = Money(new EvalFact { Kind = "invoiceAmount", Card = "nubank" });
        var dueDate = Facts.Compute(new EvalFact { Kind = "invoiceDueDate", Card = "Nubank" });

        // Assert: fecha em 03/12 e vence em 10/12
        Assert.Equal("2026-12", open.ReferenceMonth);
        Assert.Equal(open.TotalAmount, amount);
        var group = Assert.Single(dueDate.TextGroups);
        Assert.Equal(["10/12", "10 de dezembro"], group);
    }

    [Fact]
    public void RecurringKeywords_ShouldListTheSubscriptionsPaidEveryMonth()
    {
        // Act
        var result = Facts.Compute(new EvalFact { Kind = "recurringKeywords", Category = "Assinaturas" });

        // Assert
        Assert.Equal(["netflix", "spotify"], result.TextGroups.Select(group => Assert.Single(group)));
    }

    [Fact]
    public void Compute_WithUnknownFactOrMissingData_ShouldThrow()
    {
        // Act & Assert
        Assert.Throws<InvalidOperationException>(() => Facts.Compute(new EvalFact { Kind = "inexistente" }));
        Assert.Throws<InvalidOperationException>(() => Facts.Compute(new EvalFact { Kind = "invoiceAmount", Card = "Nubank", ReferenceMonth = "2026-01" }));
        Assert.Throws<InvalidOperationException>(() => Facts.Compute(new EvalFact { Kind = "largestExpense", Start = "2026-03-01", End = "2026-03-31" }));
    }
}
