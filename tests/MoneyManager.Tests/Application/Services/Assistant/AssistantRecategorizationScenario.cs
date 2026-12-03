using MongoDB.Bson;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Interfaces;
using NSubstitute;

namespace MoneyManager.Tests.Application.Services.Assistant;

/// <summary>
/// Transações, compras de cartão, categorias e propostas de dois usuários atrás de um
/// <see cref="IUnitOfWork"/> simulado, para a ferramenta <c>propor_recategorizacao</c> e a
/// confirmação. As propostas ficam em memória e a troca de situação reproduz o filtro atômico do
/// repositório real.
/// </summary>
internal sealed class AssistantRecategorizationScenario
{
    public const string UserId = "user-a";
    public const string OtherUserId = "user-b";

    public static readonly FixedTimeProvider Time = AssistantToolScenario.Time;

    public List<Transaction> Transactions { get; } = [];
    public List<CreditCardTransaction> CardItems { get; } = [];
    public List<Category> Categories { get; } = [];
    public List<Account> Accounts { get; } = [];
    public List<CreditCard> Cards { get; } = [];
    public List<CreditCardInvoice> Invoices { get; } = [];
    public List<AssistantPendingAction> Actions { get; } = [];

    /// <summary>Situação dos itens gravada em cada chamada a <c>UpdateItemsAsync</c>, na ordem.</summary>
    public List<List<AssistantRecategorizationItemStatus>> ItemUpdates { get; } = [];

    public IUnitOfWork UnitOfWork { get; } = Substitute.For<IUnitOfWork>();

    public DateTime Now => Time.GetUtcNow().UtcDateTime;

    public AssistantRecategorizationScenario()
    {
        var transactions = Substitute.For<ITransactionRepository>();
        transactions.GetByIdAsync(Arg.Any<string>()).Returns(call => Transactions.FirstOrDefault(t => t.Id == call.Arg<string>()));
        UnitOfWork.Transactions.Returns(transactions);

        var cardItems = Substitute.For<ICreditCardTransactionRepository>();
        cardItems.GetByIdAsync(Arg.Any<string>()).Returns(call => CardItems.FirstOrDefault(t => t.Id == call.Arg<string>()));
        cardItems.GetByParentAsync(Arg.Any<string>(), Arg.Any<string>())
            .Returns(call => CardItems.Where(t => t.UserId == call.ArgAt<string>(0) && t.ParentTransactionId == call.ArgAt<string>(1)).ToList());
        UnitOfWork.CreditCardTransactions.Returns(cardItems);

        var categories = Substitute.For<IRepository<Category>>();
        categories.GetByIdAsync(Arg.Any<string>()).Returns(call => Categories.FirstOrDefault(c => c.Id == call.Arg<string>()));
        UnitOfWork.Categories.Returns(categories);

        var accounts = Substitute.For<IRepository<Account>>();
        accounts.GetByIdAsync(Arg.Any<string>()).Returns(call => Accounts.FirstOrDefault(a => a.Id == call.Arg<string>()));
        UnitOfWork.Accounts.Returns(accounts);

        var cards = Substitute.For<ICreditCardRepository>();
        cards.GetByIdAsync(Arg.Any<string>()).Returns(call => Cards.FirstOrDefault(c => c.Id == call.Arg<string>()));
        UnitOfWork.CreditCards.Returns(cards);

        var invoices = Substitute.For<ICreditCardInvoiceRepository>();
        invoices.GetByIdAsync(Arg.Any<string>()).Returns(call => Invoices.FirstOrDefault(i => i.Id == call.Arg<string>()));
        UnitOfWork.CreditCardInvoices.Returns(invoices);

        var actions = Substitute.For<IAssistantPendingActionRepository>();
        actions.AddAsync(Arg.Any<AssistantPendingAction>()).Returns(call =>
        {
            Actions.Add(call.Arg<AssistantPendingAction>());
            return call.Arg<AssistantPendingAction>();
        });
        actions.GetByIdAsync(Arg.Any<string>()).Returns(call => Clone(Actions.FirstOrDefault(a => a.Id == call.Arg<string>())));
        actions.GetByIdsAsync(Arg.Any<string>(), Arg.Any<IReadOnlyCollection<string>>())
            .Returns(call => Actions
                .Where(a => a.UserId == call.ArgAt<string>(0) && call.ArgAt<IReadOnlyCollection<string>>(1).Contains(a.Id))
                .Select(a => Clone(a)!)
                .ToList());
        actions.TryChangeStatusAsync(
                Arg.Any<string>(), Arg.Any<string>(), Arg.Any<AssistantPendingActionStatus>(), Arg.Any<AssistantPendingActionStatus>(),
                Arg.Any<DateTime?>(), Arg.Any<DateTime>(), Arg.Any<DateTime?>())
            .Returns(call =>
            {
                var action = Actions.FirstOrDefault(a => a.Id == call.ArgAt<string>(0)
                                                         && a.UserId == call.ArgAt<string>(1)
                                                         && a.Status == call.ArgAt<AssistantPendingActionStatus>(2)
                                                         && (call.ArgAt<DateTime?>(6) is not { } instant || a.ExpiresAt > instant));
                if (action is null)
                    return false;

                action.Status = call.ArgAt<AssistantPendingActionStatus>(3);
                action.ResolvedAt = call.ArgAt<DateTime?>(4);
                action.UpdatedAt = call.ArgAt<DateTime>(5);
                return true;
            });
        actions.UpdateItemsAsync(
                Arg.Any<string>(), Arg.Any<string>(), Arg.Any<IReadOnlyList<AssistantRecategorizationItem>>(), Arg.Any<DateTime>())
            .Returns(call =>
            {
                var items = call.ArgAt<IReadOnlyList<AssistantRecategorizationItem>>(2);
                ItemUpdates.Add(items.Select(item => item.Status).ToList());
                var action = Actions.FirstOrDefault(a => a.Id == call.ArgAt<string>(0) && a.UserId == call.ArgAt<string>(1));
                if (action is not null)
                {
                    action.Items = items.Select(CloneItem).ToList();
                    action.UpdatedAt = call.ArgAt<DateTime>(3);
                }

                return Task.CompletedTask;
            });
        UnitOfWork.AssistantPendingActions.Returns(actions);
    }

    public static string NewId() => ObjectId.GenerateNewId().ToString();

    public Category AddCategory(string userId, string name, CategoryType type = CategoryType.Expense)
    {
        var category = new Category { Id = NewId(), UserId = userId, Name = name, Type = type };
        Categories.Add(category);
        return category;
    }

    public Account AddAccount(string userId, string name = "Conta corrente")
    {
        var account = new Account { Id = NewId(), UserId = userId, Name = name, Currency = "BRL" };
        Accounts.Add(account);
        return account;
    }

    public Transaction AddTransaction(
        string userId,
        Account account,
        string? categoryId,
        TransactionType type = TransactionType.Expense,
        decimal amount = 27.40m,
        string description = "UBER *TRIP")
    {
        var transaction = new Transaction
        {
            Id = NewId(),
            UserId = userId,
            AccountId = account.Id,
            CategoryId = categoryId,
            Type = type,
            Amount = amount,
            Date = new DateTime(2026, 11, 30, 0, 0, 0, DateTimeKind.Utc),
            Description = description,
            Tags = ["trabalho"],
            Notes = "nota",
            Status = TransactionStatus.Completed,
            Source = "bank_sync",
            ExternalId = "ext-1",
            OpenBankingCategoryId = "05010000"
        };
        Transactions.Add(transaction);
        return transaction;
    }

    /// <summary>
    /// Compra no cartão com uma parcela por fatura. A primeira parcela é a "mãe" (sem
    /// <c>ParentTransactionId</c>); as demais apontam para ela, como grava o serviço de cartão.
    /// </summary>
    public List<CreditCardTransaction> AddCardPurchase(
        string userId,
        string? categoryId,
        int installments = 1,
        decimal totalAmount = 900m,
        InvoiceStatus invoiceStatus = InvoiceStatus.Open,
        string description = "Geladeira")
    {
        var card = new CreditCard { Id = NewId(), UserId = userId, Name = "Nubank", Currency = "BRL" };
        Cards.Add(card);

        var items = new List<CreditCardTransaction>();
        for (var number = 1; number <= installments; number++)
        {
            var invoice = new CreditCardInvoice { Id = NewId(), UserId = userId, CreditCardId = card.Id, Status = invoiceStatus };
            Invoices.Add(invoice);

            items.Add(new CreditCardTransaction
            {
                Id = NewId(),
                UserId = userId,
                CreditCardId = card.Id,
                InvoiceId = invoice.Id,
                Description = description,
                CategoryId = categoryId,
                PurchaseDate = new DateTime(2026, 10, 28, 0, 0, 0, DateTimeKind.Utc),
                TotalAmount = totalAmount,
                InstallmentAmount = totalAmount / installments,
                InstallmentNumber = number,
                TotalInstallments = installments,
                ParentTransactionId = number == 1 ? null : items[0].Id
            });
        }

        CardItems.AddRange(items);
        return items;
    }

    public AssistantPendingAction AddAction(
        string userId,
        string transactionId,
        AssistantTransactionSource source,
        string? fromCategoryId,
        Category to,
        AssistantPendingActionStatus status = AssistantPendingActionStatus.Pending,
        DateTime? expiresAt = null)
    {
        var action = new AssistantPendingAction
        {
            UserId = userId,
            ConversationId = NewId(),
            MessageId = NewId(),
            Status = status,
            Payload = new AssistantRecategorizationPayload
            {
                Source = source,
                TransactionId = transactionId,
                Description = "UBER *TRIP",
                Amount = 27.40m,
                FromCategoryId = fromCategoryId,
                FromCategoryName = "Transporte",
                ToCategoryId = to.Id,
                ToCategoryName = to.Name
            },
            ExpiresAt = expiresAt ?? Now.AddMinutes(5),
            CreatedAt = Now.AddMinutes(-5),
            UpdatedAt = Now.AddMinutes(-5)
        };
        Actions.Add(action);
        return action;
    }

    /// <summary>
    /// Lote pendente com uma transação por item, todas indo para <paramref name="to"/>; a categoria
    /// atual de cada item é a da transação no momento.
    /// </summary>
    public AssistantPendingAction AddBatchAction(
        string userId,
        Category to,
        IEnumerable<(string TransactionId, AssistantTransactionSource Source, string? FromCategoryId)> items,
        AssistantPendingActionStatus status = AssistantPendingActionStatus.Pending,
        DateTime? expiresAt = null)
    {
        var action = new AssistantPendingAction
        {
            UserId = userId,
            ConversationId = NewId(),
            MessageId = NewId(),
            Type = AssistantPendingActionType.RecategorizeBatch,
            Status = status,
            Items = items.Select(item => new AssistantRecategorizationItem
            {
                Payload = new AssistantRecategorizationPayload
                {
                    Source = item.Source,
                    TransactionId = item.TransactionId,
                    Description = "UBER *TRIP",
                    Amount = 27.40m,
                    FromCategoryId = item.FromCategoryId,
                    FromCategoryName = "Sem categoria",
                    ToCategoryId = to.Id,
                    ToCategoryName = to.Name
                }
            }).ToList(),
            ExpiresAt = expiresAt ?? Now.AddMinutes(5),
            CreatedAt = Now.AddMinutes(-5),
            UpdatedAt = Now.AddMinutes(-5)
        };
        Actions.Add(action);
        return action;
    }

    private static AssistantRecategorizationItem CloneItem(AssistantRecategorizationItem item) => new()
    {
        Payload = item.Payload,
        Status = item.Status,
        FailureMessage = item.FailureMessage
    };

    /// <summary>Cópia, como uma leitura nova do banco: mudar o objeto lido não muda o "banco".</summary>
    private static AssistantPendingAction? Clone(AssistantPendingAction? action)
        => action is null
            ? null
            : new AssistantPendingAction
            {
                Id = action.Id,
                UserId = action.UserId,
                ConversationId = action.ConversationId,
                MessageId = action.MessageId,
                Type = action.Type,
                Payload = action.Payload,
                Items = action.Items.Select(CloneItem).ToList(),
                Status = action.Status,
                ExpiresAt = action.ExpiresAt,
                ResolvedAt = action.ResolvedAt,
                CreatedAt = action.CreatedAt,
                UpdatedAt = action.UpdatedAt
            };
}
