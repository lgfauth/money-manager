using System.Text.Json;
using MoneyManager.Application.Services.Assistant;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Interfaces;
using NSubstitute;

namespace MoneyManager.Tests.Application.Services.Assistant;

/// <summary>
/// Dados de vários usuários atrás de um <see cref="IUnitOfWork"/> simulado. Cada repositório
/// filtra pelo usuário recebido, como os repositórios reais, para os testes de isolamento.
/// </summary>
internal sealed class AssistantToolScenario
{
    public const string UserId = "user-a";
    public const string OtherUserId = "user-b";

    // 01/12/2026 12:00 em Brasília
    public static readonly FixedTimeProvider Time = new(new DateTimeOffset(2026, 12, 1, 15, 0, 0, TimeSpan.Zero));

    public List<UserSettings> Settings { get; } = [];
    public List<Account> Accounts { get; } = [];
    public List<CreditCard> Cards { get; } = [];
    public List<Category> Categories { get; } = [];
    public List<CreditCardInvoice> Invoices { get; } = [];
    public List<Transaction> Transactions { get; } = [];
    public List<CreditCardTransaction> CardItems { get; } = [];
    public List<Budget> Budgets { get; } = [];

    public IUnitOfWork CreateUnitOfWork()
    {
        var unitOfWork = Substitute.For<IUnitOfWork>();

        var settings = Substitute.For<IRepository<UserSettings>>();
        settings.GetByUserIdAsync(Arg.Any<string>()).Returns(call => Settings.Where(s => s.UserId == call.Arg<string>()).ToList());
        unitOfWork.UserSettings.Returns(settings);

        var accounts = Substitute.For<IRepository<Account>>();
        accounts.GetByUserIdAsync(Arg.Any<string>()).Returns(call => Accounts.Where(a => a.UserId == call.Arg<string>()).ToList());
        unitOfWork.Accounts.Returns(accounts);

        var cards = Substitute.For<ICreditCardRepository>();
        cards.GetByUserAsync(Arg.Any<string>()).Returns(call => Cards.Where(c => c.UserId == call.Arg<string>() && !c.IsDeleted).ToList());
        unitOfWork.CreditCards.Returns(cards);

        var categories = Substitute.For<IRepository<Category>>();
        categories.GetByUserIdAsync(Arg.Any<string>()).Returns(call => Categories.Where(c => c.UserId == call.Arg<string>()).ToList());
        unitOfWork.Categories.Returns(categories);

        var budgets = Substitute.For<IRepository<Budget>>();
        budgets.GetByUserIdAsync(Arg.Any<string>()).Returns(call => Budgets.Where(b => b.UserId == call.Arg<string>()).ToList());
        unitOfWork.Budgets.Returns(budgets);

        var invoices = Substitute.For<ICreditCardInvoiceRepository>();
        invoices.GetByUserAsync(Arg.Any<string>()).Returns(call => Invoices.Where(i => i.UserId == call.Arg<string>()).ToList());
        unitOfWork.CreditCardInvoices.Returns(invoices);

        var transactions = Substitute.For<ITransactionRepository>();
        transactions.GetByUserFromDateAsync(Arg.Any<string>(), Arg.Any<DateTime>())
            .Returns(call => Transactions
                .Where(t => t.UserId == call.ArgAt<string>(0) && t.Date >= call.ArgAt<DateTime>(1).Date && !t.IsDeleted)
                .ToList());
        unitOfWork.Transactions.Returns(transactions);

        var cardItems = Substitute.For<ICreditCardTransactionRepository>();
        // Reproduz o filtro do repositório: à vista a partir de fromDate, parceladas a partir da janela retroativa
        cardItems.GetByUserFromPurchaseDateAsync(Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<DateTime>())
            .Returns(call => CardItems
                .Where(t => t.UserId == call.ArgAt<string>(0) && !t.IsDeleted)
                .Where(t => t.PurchaseDate >= call.ArgAt<DateTime>(1).Date
                            || (t.TotalInstallments > 1 && t.PurchaseDate >= call.ArgAt<DateTime>(2).Date))
                .ToList());
        cardItems.GetByInvoicesAsync(Arg.Any<string>(), Arg.Any<IReadOnlyCollection<string>>())
            .Returns(call => CardItems
                .Where(t => t.UserId == call.ArgAt<string>(0) && call.ArgAt<IReadOnlyCollection<string>>(1).Contains(t.InvoiceId))
                .ToList());
        unitOfWork.CreditCardTransactions.Returns(cardItems);

        return unitOfWork;
    }

    public Account AddAccount(string userId, string id, string name, decimal balance = 0m, string currency = "BRL")
    {
        var account = new Account { Id = id, UserId = userId, Name = name, Balance = balance, Currency = currency };
        Accounts.Add(account);
        return account;
    }

    public CreditCard AddCard(string userId, string id, string name)
    {
        var card = new CreditCard { Id = id, UserId = userId, Name = name };
        Cards.Add(card);
        return card;
    }

    public Category AddCategory(string userId, string id, string name, CategoryType type = CategoryType.Expense)
    {
        var category = new Category { Id = id, UserId = userId, Name = name, Type = type };
        Categories.Add(category);
        return category;
    }

    public Transaction AddTransaction(
        string userId,
        string accountId,
        DateTime date,
        decimal amount,
        TransactionType type = TransactionType.Expense,
        string? categoryId = null,
        string description = "Lançamento",
        string? id = null)
    {
        var transaction = new Transaction
        {
            UserId = userId,
            AccountId = accountId,
            Date = date,
            Amount = amount,
            Type = type,
            CategoryId = categoryId,
            Description = description,
            Status = TransactionStatus.Completed
        };
        if (id is not null)
            transaction.Id = id;

        Transactions.Add(transaction);
        return transaction;
    }

    public List<CreditCardTransaction> AddCardPurchase(
        string userId,
        string cardId,
        DateTime purchaseDate,
        decimal installmentAmount,
        string? categoryId = null,
        string description = "Compra",
        int installments = 1)
    {
        var parentId = MongoDB.Bson.ObjectId.GenerateNewId().ToString();
        var items = Enumerable.Range(1, installments)
            .Select(number => new CreditCardTransaction
            {
                UserId = userId,
                CreditCardId = cardId,
                InvoiceId = $"inv-{cardId}-{number}",
                Description = description,
                CategoryId = categoryId,
                PurchaseDate = purchaseDate,
                InstallmentAmount = installmentAmount,
                TotalAmount = installmentAmount * installments,
                InstallmentNumber = number,
                TotalInstallments = installments,
                ParentTransactionId = installments > 1 ? parentId : null
            })
            .ToList();
        CardItems.AddRange(items);
        return items;
    }

    public static JsonElement Args(object value)
        => JsonSerializer.SerializeToElement(value);

    public static JsonElement Args(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    public static JsonElement ParseContent(AssistantToolResult result)
    {
        using var document = JsonDocument.Parse(result.ModelContent);
        return document.RootElement.Clone();
    }
}
