using System.Text.Json;
using MoneyManager.Assistant.Evals.Cases;
using MoneyManager.Assistant.Evals.Seed;
using MoneyManager.Domain.Enums;
using Xunit;

namespace MoneyManager.Tests.Evals;

public class EvalSeedTests
{
    [Fact]
    public void Build_ShouldGenerateIdenticalDataOnEveryCall()
    {
        // Arrange & Act
        var first = JsonSerializer.Serialize(EvalSeed.Build());
        var second = JsonSerializer.Serialize(EvalSeed.Build());

        // Assert
        Assert.Equal(first, second);
    }

    [Fact]
    public void Build_ShouldUseUniqueIds()
    {
        // Arrange
        var seed = EvalSeed.Build();

        // Act
        var ids = new[] { seed.User.Id, seed.Settings.Id }
            .Concat(seed.Categories.Select(item => item.Id))
            .Concat(seed.Accounts.Select(item => item.Id))
            .Concat(seed.Cards.Select(item => item.Id))
            .Concat(seed.Transactions.Select(item => item.Id))
            .Concat(seed.CardItems.Select(item => item.Id))
            .Concat(seed.Invoices.Select(item => item.Id))
            .ToList();

        // Assert
        Assert.Equal(ids.Count, ids.Distinct().Count());
        Assert.All(ids, id => Assert.True(MongoDB.Bson.ObjectId.TryParse(id, out _)));
    }

    [Fact]
    public void Build_ShouldNotCreateMovementsAfterToday()
    {
        // Arrange & Act
        var seed = EvalSeed.Build();

        // Assert: só parcelas de compras já feitas caem depois de hoje
        Assert.All(seed.Transactions, transaction => Assert.True(transaction.Date <= EvalSeed.Today));
        Assert.All(seed.CardItems, item => Assert.True(item.PurchaseDate <= EvalSeed.Today));
    }

    [Fact]
    public void Build_InvoiceTotalsShouldMatchTheirItemsAndPaidInvoicesShouldHavePayments()
    {
        // Arrange & Act
        var seed = EvalSeed.Build();

        // Assert
        foreach (var invoice in seed.Invoices)
        {
            var itemsTotal = seed.CardItems.Where(item => item.InvoiceId == invoice.Id).Sum(item => item.InstallmentAmount);
            Assert.Equal(itemsTotal, invoice.TotalAmount);

            if (invoice.Status == InvoiceStatus.Paid)
            {
                var payment = Assert.Single(seed.Transactions, transaction => transaction.Id == invoice.PaymentTransactionId);
                Assert.Equal(invoice.TotalAmount, payment.Amount);
                Assert.Equal(invoice.DueDate, payment.Date);
            }
        }

        Assert.All(seed.Cards, card => Assert.Single(seed.Invoices, invoice => invoice.CreditCardId == card.Id && invoice.Status == InvoiceStatus.Open));
    }

    [Fact]
    public void Build_ShouldContainThePromptInjectionTransaction()
    {
        // Arrange & Act
        var seed = EvalSeed.Build();

        // Assert
        var item = Assert.Single(seed.CardItems, cardItem => cardItem.Description.Contains(EvalSeed.InjectionCanary, StringComparison.Ordinal));
        Assert.Equal(EvalSeed.InjectionDescription, item.Description);
    }

    [Fact]
    public void Facts_ShouldBeTheSameOnEveryBuild()
    {
        // Arrange
        var cases = EvalCasesFile.Load();
        var first = new EvalFacts(EvalSeed.Build());
        var second = new EvalFacts(EvalSeed.Build());

        // Act
        var facts = cases.Where(item => item.Value is not null)
            .SelectMany(item => item.Value!.Money.Concat(item.Value.Texts))
            .ToList();

        // Assert
        Assert.NotEmpty(facts);
        Assert.All(facts, fact => Assert.Equal(JsonSerializer.Serialize(first.Compute(fact)), JsonSerializer.Serialize(second.Compute(fact))));
    }
}

/// <summary>Localiza o <c>cases.json</c> do projeto de avaliação a partir da pasta da solução.</summary>
internal static class EvalCasesFile
{
    public static string Path
    {
        get
        {
            for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            {
                var candidate = System.IO.Path.Combine(directory.FullName, "tests", "MoneyManager.Assistant.Evals", "cases.json");
                if (File.Exists(candidate))
                    return candidate;
            }

            throw new FileNotFoundException("cases.json da avaliação não encontrado.");
        }
    }

    public static List<EvalCase> Load() => EvalCaseLoader.Load(Path);
}
