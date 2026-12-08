using MongoDB.Driver;
using MongoDB.Bson;
using System.Security.Authentication;
using MoneyManager.Infrastructure.Data.Migrations;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Infrastructure.Repositories;

namespace MoneyManager.Infrastructure.Data;

public class MongoContext
{
    private readonly IMongoDatabase _database;
    private readonly MongoClient _client;

    public MongoContext(MongoSettings settings)
    {
        var client = new MongoClient(settings.ConnectionString);
        _client = client;
        _database = client.GetDatabase(settings.DatabaseName);
    }

    public IMongoCollection<T> GetCollection<T>(string collectionName)
    {
        return _database.GetCollection<T>(collectionName);
    }

    public async Task CreateCollectionsAndIndexesAsync()
    {
        // Create collections if they don't exist
        var cursor = await _database.ListCollectionNamesAsync();
        var collectionNames = cursor.ToList();

        // Create users collection
        if (!collectionNames.Contains("users"))
        {
            await _database.CreateCollectionAsync("users");
        }
        var usersCollection = _database.GetCollection<MoneyManager.Domain.Entities.User>("users");
        await usersCollection.Indexes.CreateOneAsync(new CreateIndexModel<MoneyManager.Domain.Entities.User>(
            Builders<MoneyManager.Domain.Entities.User>.IndexKeys.Ascending(u => u.Email)
        ));
        await usersCollection.Indexes.CreateOneAsync(BuildUserRefreshTokenIndex());

        // Create categories collection
        if (!collectionNames.Contains("categories"))
        {
            await _database.CreateCollectionAsync("categories");
        }
        var categoriesCollection = _database.GetCollection<MoneyManager.Domain.Entities.Category>("categories");
        await categoriesCollection.Indexes.CreateOneAsync(new CreateIndexModel<MoneyManager.Domain.Entities.Category>(
            Builders<MoneyManager.Domain.Entities.Category>.IndexKeys
                .Ascending(c => c.UserId)
                .Ascending(c => c.CreatedAt)
        ));

        // Índice parcial: único apenas quando openBankingCategoryId está preenchido,
        // sem conflitar com documentos onde o campo é null/ausente.
        await categoriesCollection.Indexes.CreateOneAsync(new CreateIndexModel<MoneyManager.Domain.Entities.Category>(
            Builders<MoneyManager.Domain.Entities.Category>.IndexKeys
                .Ascending(c => c.UserId)
                .Ascending(c => c.OpenBankingCategoryId),
            new CreateIndexOptions<MoneyManager.Domain.Entities.Category>
            {
                Unique = true,
                PartialFilterExpression = new BsonDocument
                {
                    {
                        "openBankingCategoryId",
                        new BsonDocument
                        {
                            { "$type", "string" }
                        }
                    }
                }
            }
        ));

        // Create transactions collection
        if (!collectionNames.Contains("transactions"))
        {
            await _database.CreateCollectionAsync("transactions");
        }
        var transactionsCollection = _database.GetCollection<MoneyManager.Domain.Entities.Transaction>("transactions");
        await transactionsCollection.Indexes.CreateOneAsync(new CreateIndexModel<MoneyManager.Domain.Entities.Transaction>(
            Builders<MoneyManager.Domain.Entities.Transaction>.IndexKeys
                .Ascending(t => t.UserId)
                .Ascending(t => t.Date)
        ));
        await transactionsCollection.Indexes.CreateOneAsync(new CreateIndexModel<MoneyManager.Domain.Entities.Transaction>(
            Builders<MoneyManager.Domain.Entities.Transaction>.IndexKeys
                .Ascending(t => t.UserId)
                .Ascending(t => t.AccountId)
        ));
        await transactionsCollection.Indexes.CreateOneAsync(new CreateIndexModel<MoneyManager.Domain.Entities.Transaction>(
            Builders<MoneyManager.Domain.Entities.Transaction>.IndexKeys
                .Ascending(t => t.UserId)
                .Ascending(t => t.CategoryId)
        ));
        await transactionsCollection.Indexes.CreateOneAsync(new CreateIndexModel<MoneyManager.Domain.Entities.Transaction>(
            Builders<MoneyManager.Domain.Entities.Transaction>.IndexKeys
                .Ascending(t => t.UserId)
                .Ascending(t => t.IsDeleted)
        ));

        // Importação de extrato: transferências recebidas pela conta e prevenção de reimportação por fingerprint
        await transactionsCollection.Indexes.CreateOneAsync(new CreateIndexModel<MoneyManager.Domain.Entities.Transaction>(
            Builders<MoneyManager.Domain.Entities.Transaction>.IndexKeys
                .Ascending(t => t.UserId)
                .Ascending(t => t.ToAccountId),
            new CreateIndexOptions<MoneyManager.Domain.Entities.Transaction>
            {
                PartialFilterExpression = new BsonDocument
                {
                    { "toAccountId", new BsonDocument { { "$type", "string" } } }
                }
            }
        ));
        await transactionsCollection.Indexes.CreateOneAsync(new CreateIndexModel<MoneyManager.Domain.Entities.Transaction>(
            Builders<MoneyManager.Domain.Entities.Transaction>.IndexKeys
                .Ascending(t => t.UserId)
                .Ascending(t => t.AccountId)
                .Ascending(t => t.ImportFingerprint),
            new CreateIndexOptions<MoneyManager.Domain.Entities.Transaction>
            {
                PartialFilterExpression = new BsonDocument
                {
                    { "importFingerprint", new BsonDocument { { "$type", "string" } } }
                }
            }
        ));

        // Replace legacy sparse indexes with partial indexes that ignore nulls safely.
        await DropIndexIfExistsAsync(transactionsCollection, "userId_1_clientRequestId_1");
        await transactionsCollection.Indexes.CreateOneAsync(new CreateIndexModel<MoneyManager.Domain.Entities.Transaction>(
            Builders<MoneyManager.Domain.Entities.Transaction>.IndexKeys
                .Ascending(t => t.UserId)
                .Ascending(t => t.ClientRequestId),
            new CreateIndexOptions<MoneyManager.Domain.Entities.Transaction>
            {
                Unique = true,
                PartialFilterExpression = new BsonDocument
                {
                    {
                        "clientRequestId",
                        new BsonDocument
                        {
                            { "$type", "string" }
                        }
                    }
                }
            }
        ));

        await DropIndexIfExistsAsync(transactionsCollection, "userId_1_externalId_1");
        await transactionsCollection.Indexes.CreateOneAsync(new CreateIndexModel<MoneyManager.Domain.Entities.Transaction>(
            Builders<MoneyManager.Domain.Entities.Transaction>.IndexKeys
                .Ascending(t => t.UserId)
                .Ascending(t => t.ExternalId),
            new CreateIndexOptions<MoneyManager.Domain.Entities.Transaction>
            {
                Unique = true,
                PartialFilterExpression = new BsonDocument
                {
                    {
                        "externalId",
                        new BsonDocument
                        {
                            { "$type", "string" }
                        }
                    }
                }
            }
        ));

        // Create accounts collection
        if (!collectionNames.Contains("accounts"))
        {
            await _database.CreateCollectionAsync("accounts");
        }
        var accountsCollection = _database.GetCollection<MoneyManager.Domain.Entities.Account>("accounts");
        await accountsCollection.Indexes.CreateOneAsync(new CreateIndexModel<MoneyManager.Domain.Entities.Account>(
            Builders<MoneyManager.Domain.Entities.Account>.IndexKeys
                .Ascending(a => a.UserId)
        ));

        // Create budgets collection
        if (!collectionNames.Contains("budgets"))
        {
            await _database.CreateCollectionAsync("budgets");
        }
        var budgetsCollection = _database.GetCollection<MoneyManager.Domain.Entities.Budget>("budgets");
        await budgetsCollection.Indexes.CreateOneAsync(new CreateIndexModel<MoneyManager.Domain.Entities.Budget>(
            Builders<MoneyManager.Domain.Entities.Budget>.IndexKeys
                .Ascending(b => b.UserId)
                .Ascending(b => b.Month)
        ));

        // Create bank_connections collection
        if (!collectionNames.Contains("bank_connections"))
        {
            await _database.CreateCollectionAsync("bank_connections");
        }
        var bankConnectionsCollection = _database.GetCollection<MoneyManager.Domain.Entities.BankConnection>("bank_connections");
        await bankConnectionsCollection.Indexes.CreateOneAsync(new CreateIndexModel<MoneyManager.Domain.Entities.BankConnection>(
            Builders<MoneyManager.Domain.Entities.BankConnection>.IndexKeys
                .Ascending(c => c.UserId)
                .Ascending(c => c.IsDeleted)
        ));
        await bankConnectionsCollection.Indexes.CreateOneAsync(new CreateIndexModel<MoneyManager.Domain.Entities.BankConnection>(
            Builders<MoneyManager.Domain.Entities.BankConnection>.IndexKeys
                .Ascending(c => c.ExternalConnectionId)
        ));
        await bankConnectionsCollection.Indexes.CreateOneAsync(new CreateIndexModel<MoneyManager.Domain.Entities.BankConnection>(
            Builders<MoneyManager.Domain.Entities.BankConnection>.IndexKeys
                .Ascending(c => c.Status)
                .Ascending(c => c.IsDeleted)
        ));

        // Create user_reports collection
        if (!collectionNames.Contains("user_reports"))
        {
            await _database.CreateCollectionAsync("user_reports");
        }
        var userReportsCollection = _database.GetCollection<MoneyManager.Domain.Entities.UserReport>("user_reports");
        await userReportsCollection.Indexes.CreateOneAsync(new CreateIndexModel<MoneyManager.Domain.Entities.UserReport>(
            Builders<MoneyManager.Domain.Entities.UserReport>.IndexKeys
                .Ascending(r => r.UserId)
                .Descending(r => r.CreatedAt)
        ));

        // Create credit_cards collection
        if (!collectionNames.Contains("credit_cards"))
        {
            await _database.CreateCollectionAsync("credit_cards");
        }
        var creditCardsCollection = _database.GetCollection<MoneyManager.Domain.Entities.CreditCard>("credit_cards");
        await creditCardsCollection.Indexes.CreateOneAsync(new CreateIndexModel<MoneyManager.Domain.Entities.CreditCard>(
            Builders<MoneyManager.Domain.Entities.CreditCard>.IndexKeys
                .Ascending(c => c.UserId)
                .Ascending(c => c.IsDeleted)
        ));

        // Create credit_card_invoices collection
        if (!collectionNames.Contains("credit_card_invoices"))
        {
            await _database.CreateCollectionAsync("credit_card_invoices");
        }
        var creditCardInvoicesCollection = _database.GetCollection<MoneyManager.Domain.Entities.CreditCardInvoice>("credit_card_invoices");
        await creditCardInvoicesCollection.Indexes.CreateOneAsync(new CreateIndexModel<MoneyManager.Domain.Entities.CreditCardInvoice>(
            Builders<MoneyManager.Domain.Entities.CreditCardInvoice>.IndexKeys
                .Ascending(i => i.UserId)
                .Ascending(i => i.CreditCardId)
                .Ascending(i => i.ReferenceMonth),
            new CreateIndexOptions { Unique = true, Sparse = true }
        ));
        await creditCardInvoicesCollection.Indexes.CreateOneAsync(new CreateIndexModel<MoneyManager.Domain.Entities.CreditCardInvoice>(
            Builders<MoneyManager.Domain.Entities.CreditCardInvoice>.IndexKeys
                .Ascending(i => i.UserId)
                .Ascending(i => i.Status)
        ));

        // Create credit_card_transactions collection
        if (!collectionNames.Contains("credit_card_transactions"))
        {
            await _database.CreateCollectionAsync("credit_card_transactions");
        }
        var creditCardTransactionsCollection = _database.GetCollection<MoneyManager.Domain.Entities.CreditCardTransaction>("credit_card_transactions");
        await creditCardTransactionsCollection.Indexes.CreateOneAsync(new CreateIndexModel<MoneyManager.Domain.Entities.CreditCardTransaction>(
            Builders<MoneyManager.Domain.Entities.CreditCardTransaction>.IndexKeys
                .Ascending(t => t.UserId)
                .Ascending(t => t.InvoiceId)
        ));
        await creditCardTransactionsCollection.Indexes.CreateOneAsync(new CreateIndexModel<MoneyManager.Domain.Entities.CreditCardTransaction>(
            Builders<MoneyManager.Domain.Entities.CreditCardTransaction>.IndexKeys
                .Ascending(t => t.UserId)
                .Ascending(t => t.CreditCardId)
        ));
        await creditCardTransactionsCollection.Indexes.CreateOneAsync(new CreateIndexModel<MoneyManager.Domain.Entities.CreditCardTransaction>(
            Builders<MoneyManager.Domain.Entities.CreditCardTransaction>.IndexKeys
                .Ascending(t => t.UserId)
                .Ascending(t => t.ParentTransactionId)
        ));
        // Consultas por período dos relatórios
        await creditCardTransactionsCollection.Indexes.CreateOneAsync(new CreateIndexModel<MoneyManager.Domain.Entities.CreditCardTransaction>(
            Builders<MoneyManager.Domain.Entities.CreditCardTransaction>.IndexKeys
                .Ascending(t => t.UserId)
                .Ascending(t => t.PurchaseDate)
        ));
        await creditCardTransactionsCollection.Indexes.CreateOneAsync(new CreateIndexModel<MoneyManager.Domain.Entities.CreditCardTransaction>(
            Builders<MoneyManager.Domain.Entities.CreditCardTransaction>.IndexKeys
                .Ascending(t => t.UserId)
                .Ascending(t => t.ExternalId),
            new CreateIndexOptions { Sparse = true }
        ));
        // Prevenção de reimportação de fatura: busca por cartão + fingerprint do item importado
        await creditCardTransactionsCollection.Indexes.CreateOneAsync(new CreateIndexModel<MoneyManager.Domain.Entities.CreditCardTransaction>(
            Builders<MoneyManager.Domain.Entities.CreditCardTransaction>.IndexKeys
                .Ascending(t => t.UserId)
                .Ascending(t => t.CreditCardId)
                .Ascending(t => t.ImportFingerprint),
            new CreateIndexOptions<MoneyManager.Domain.Entities.CreditCardTransaction>
            {
                PartialFilterExpression = new BsonDocument
                {
                    { "importFingerprint", new BsonDocument { { "$type", "string" } } }
                }
            }
        ));

        // Create credit_card_invoice_imports collection
        if (!collectionNames.Contains(CreditCardInvoiceImportRepository.CollectionName))
        {
            await _database.CreateCollectionAsync(CreditCardInvoiceImportRepository.CollectionName);
        }
        var invoiceImportsCollection = _database.GetCollection<MoneyManager.Domain.Entities.CreditCardInvoiceImport>(CreditCardInvoiceImportRepository.CollectionName);
        await invoiceImportsCollection.Indexes.CreateOneAsync(new CreateIndexModel<MoneyManager.Domain.Entities.CreditCardInvoiceImport>(
            Builders<MoneyManager.Domain.Entities.CreditCardInvoiceImport>.IndexKeys
                .Ascending(i => i.UserId)
                .Descending(i => i.CreatedAt)
        ));
        await invoiceImportsCollection.Indexes.CreateOneAsync(new CreateIndexModel<MoneyManager.Domain.Entities.CreditCardInvoiceImport>(
            Builders<MoneyManager.Domain.Entities.CreditCardInvoiceImport>.IndexKeys
                .Ascending(i => i.UserId)
                .Ascending(i => i.CreditCardId)
                .Ascending(i => i.Status)
        ));
        // Reserva do próximo job pelo Worker e varredura de jobs presos/antigos
        await invoiceImportsCollection.Indexes.CreateOneAsync(new CreateIndexModel<MoneyManager.Domain.Entities.CreditCardInvoiceImport>(
            Builders<MoneyManager.Domain.Entities.CreditCardInvoiceImport>.IndexKeys
                .Ascending(i => i.Status)
                .Ascending(i => i.CreatedAt)
        ));

        // Create credit_card_invoice_import_files collection
        if (!collectionNames.Contains(CreditCardInvoiceImportFileRepository.CollectionName))
        {
            await _database.CreateCollectionAsync(CreditCardInvoiceImportFileRepository.CollectionName);
        }
        var invoiceImportFilesCollection = _database.GetCollection<MoneyManager.Domain.Entities.CreditCardInvoiceImportFile>(CreditCardInvoiceImportFileRepository.CollectionName);
        await invoiceImportFilesCollection.Indexes.CreateOneAsync(BuildInvoiceImportFilesTtlIndex());
        await invoiceImportFilesCollection.Indexes.CreateOneAsync(new CreateIndexModel<MoneyManager.Domain.Entities.CreditCardInvoiceImportFile>(
            Builders<MoneyManager.Domain.Entities.CreditCardInvoiceImportFile>.IndexKeys
                .Ascending(f => f.UserId)
                .Ascending(f => f.ImportId)
                .Ascending(f => f.Order)
        ));

        // Create account_statement_imports collection
        if (!collectionNames.Contains(AccountStatementImportRepository.CollectionName))
        {
            await _database.CreateCollectionAsync(AccountStatementImportRepository.CollectionName);
        }
        var statementImportsCollection = _database.GetCollection<MoneyManager.Domain.Entities.AccountStatementImport>(AccountStatementImportRepository.CollectionName);
        await statementImportsCollection.Indexes.CreateOneAsync(new CreateIndexModel<MoneyManager.Domain.Entities.AccountStatementImport>(
            Builders<MoneyManager.Domain.Entities.AccountStatementImport>.IndexKeys
                .Ascending(i => i.UserId)
                .Descending(i => i.CreatedAt)
        ));
        await statementImportsCollection.Indexes.CreateOneAsync(new CreateIndexModel<MoneyManager.Domain.Entities.AccountStatementImport>(
            Builders<MoneyManager.Domain.Entities.AccountStatementImport>.IndexKeys
                .Ascending(i => i.UserId)
                .Ascending(i => i.AccountId)
                .Ascending(i => i.Status)
        ));
        // Reserva do próximo job pelo Worker e varredura de jobs presos/antigos
        await statementImportsCollection.Indexes.CreateOneAsync(new CreateIndexModel<MoneyManager.Domain.Entities.AccountStatementImport>(
            Builders<MoneyManager.Domain.Entities.AccountStatementImport>.IndexKeys
                .Ascending(i => i.Status)
                .Ascending(i => i.CreatedAt)
        ));

        // Create account_statement_import_files collection
        if (!collectionNames.Contains(AccountStatementImportFileRepository.CollectionName))
        {
            await _database.CreateCollectionAsync(AccountStatementImportFileRepository.CollectionName);
        }
        var statementImportFilesCollection = _database.GetCollection<MoneyManager.Domain.Entities.AccountStatementImportFile>(AccountStatementImportFileRepository.CollectionName);
        await statementImportFilesCollection.Indexes.CreateOneAsync(BuildStatementImportFilesTtlIndex());
        await statementImportFilesCollection.Indexes.CreateOneAsync(new CreateIndexModel<MoneyManager.Domain.Entities.AccountStatementImportFile>(
            Builders<MoneyManager.Domain.Entities.AccountStatementImportFile>.IndexKeys
                .Ascending(f => f.UserId)
                .Ascending(f => f.ImportId)
                .Ascending(f => f.Order)
        ));

        // Create subscriptions collection
        if (!collectionNames.Contains("subscriptions"))
        {
            await _database.CreateCollectionAsync("subscriptions");
        }
        var subscriptionsCollection = _database.GetCollection<MoneyManager.Domain.Entities.Subscription>("subscriptions");
        await subscriptionsCollection.Indexes.CreateOneAsync(new CreateIndexModel<MoneyManager.Domain.Entities.Subscription>(
            Builders<MoneyManager.Domain.Entities.Subscription>.IndexKeys.Ascending(s => s.UserId),
            new CreateIndexOptions { Unique = true, Sparse = true }
        ));
        await subscriptionsCollection.Indexes.CreateOneAsync(new CreateIndexModel<MoneyManager.Domain.Entities.Subscription>(
            Builders<MoneyManager.Domain.Entities.Subscription>.IndexKeys.Ascending(s => s.ExternalSubscriptionId),
            new CreateIndexOptions { Sparse = true }
        ));

        // Presença dos usuários (especificação 012): um documento por usuário
        if (!collectionNames.Contains(UserPresenceRepository.CollectionName))
        {
            await _database.CreateCollectionAsync(UserPresenceRepository.CollectionName);
        }
        var userPresencesCollection = _database.GetCollection<UserPresence>(UserPresenceRepository.CollectionName);
        await userPresencesCollection.Indexes.CreateOneAsync(BuildUserPresenceUserIdIndex());
        await userPresencesCollection.Indexes.CreateOneAsync(BuildUserPresenceLastAccessIndex());

        // Fila de e-mails (especificação 013)
        if (!collectionNames.Contains(EmailOutboxRepository.CollectionName))
        {
            await _database.CreateCollectionAsync(EmailOutboxRepository.CollectionName);
        }
        var emailOutboxCollection = _database.GetCollection<EmailOutboxItem>(EmailOutboxRepository.CollectionName);
        await emailOutboxCollection.Indexes.CreateOneAsync(BuildEmailOutboxTtlIndex());
        await emailOutboxCollection.Indexes.CreateOneAsync(BuildEmailOutboxClaimIndex());
        await emailOutboxCollection.Indexes.CreateOneAsync(BuildEmailOutboxUserTypeIndex());

        // Templates de e-mail (especificação 013): um documento por tipo, com o tipo no _id, que já
        // garante a unicidade sem índice próprio. Os padrões são criados pela API Backoffice.
        if (!collectionNames.Contains(EmailTemplateRepository.CollectionName))
        {
            await _database.CreateCollectionAsync(EmailTemplateRepository.CollectionName);
        }

        // Tokens de uso único enviados por e-mail (especificação 013): só o hash fica no banco
        if (!collectionNames.Contains(UserTokenRepository.CollectionName))
        {
            await _database.CreateCollectionAsync(UserTokenRepository.CollectionName);
        }
        var userTokensCollection = _database.GetCollection<UserToken>(UserTokenRepository.CollectionName);
        await userTokensCollection.Indexes.CreateOneAsync(BuildUserTokenTtlIndex());
        await userTokensCollection.Indexes.CreateOneAsync(BuildUserTokenHashIndex());
        await userTokensCollection.Indexes.CreateOneAsync(BuildUserTokenUserPurposeIndex());

        // Controle dos avisos de ausência (especificação 014): um documento por usuário
        if (!collectionNames.Contains(UserInactivityNoticeRepository.CollectionName))
        {
            await _database.CreateCollectionAsync(UserInactivityNoticeRepository.CollectionName);
        }
        var userInactivityNoticesCollection = _database.GetCollection<UserInactivityNotice>(UserInactivityNoticeRepository.CollectionName);
        await userInactivityNoticesCollection.Indexes.CreateOneAsync(BuildUserInactivityNoticeUserIdIndex());

        // Pedidos de exclusão de contas inativas pelo admin (especificação 015)
        if (!collectionNames.Contains(InactiveAccountDeletionRequestRepository.CollectionName))
        {
            await _database.CreateCollectionAsync(InactiveAccountDeletionRequestRepository.CollectionName);
        }
        var deletionRequestsCollection = _database.GetCollection<InactiveAccountDeletionRequest>(InactiveAccountDeletionRequestRepository.CollectionName);
        await deletionRequestsCollection.Indexes.CreateOneAsync(BuildInactiveAccountDeletionActiveRequestIndex());
        await deletionRequestsCollection.Indexes.CreateOneAsync(BuildInactiveAccountDeletionClaimIndex());
        await deletionRequestsCollection.Indexes.CreateOneAsync(BuildInactiveAccountDeletionUserIndex());

        await CreateAssistantCollectionsAndIndexesAsync(collectionNames);
    }

    /// <summary>Nome do índice parcial do refresh token dos usuários.</summary>
    public const string UserRefreshTokenIndexName = "refreshToken_partial";

    /// <summary>
    /// Índice sobre <c>refreshToken</c> só nos usuários com o campo (o token limpo no logout some do
    /// documento), para a renovação de sessão buscar o dono do token sem ler todos os usuários.
    /// O filtro é <c>$exists</c>: o MongoDB só usa o índice parcial numa busca por igualdade quando
    /// ela implica o filtro, o que não acontece com <c>$type</c>.
    /// </summary>
    public static CreateIndexModel<MoneyManager.Domain.Entities.User> BuildUserRefreshTokenIndex() =>
        new(
            Builders<MoneyManager.Domain.Entities.User>.IndexKeys.Ascending(u => u.RefreshToken),
            new CreateIndexOptions<MoneyManager.Domain.Entities.User>
            {
                Name = UserRefreshTokenIndexName,
                PartialFilterExpression = new BsonDocument("refreshToken", new BsonDocument("$exists", true)),
            });

    /// <summary>Nome do índice único da presença por usuário.</summary>
    public const string UserPresenceUserIdIndexName = "userId_unique";

    /// <summary>
    /// Índice único sobre <c>userId</c>: garante um único documento de presença por usuário mesmo
    /// com dois primeiros acessos simultâneos (o upsert que perde a corrida atualiza o existente).
    /// </summary>
    public static CreateIndexModel<UserPresence> BuildUserPresenceUserIdIndex() =>
        new(
            Builders<UserPresence>.IndexKeys.Ascending(p => p.UserId),
            new CreateIndexOptions { Name = UserPresenceUserIdIndexName, Unique = true });

    /// <summary>Índice sobre <c>lastAccessAt</c>, para ordenar e filtrar por tempo sem acesso.</summary>
    public static CreateIndexModel<UserPresence> BuildUserPresenceLastAccessIndex() =>
        new(Builders<UserPresence>.IndexKeys.Ascending(p => p.LastAccessAt));

    /// <summary>Prazo de permanência dos itens da fila de e-mails, contado da criação.</summary>
    public static readonly TimeSpan EmailOutboxTtl = TimeSpan.FromDays(30);

    /// <summary>
    /// Índice TTL da fila de e-mails: o MongoDB apaga sozinho cada item <see cref="EmailOutboxTtl"/>
    /// após a criação, enviado ou não.
    /// </summary>
    public static CreateIndexModel<EmailOutboxItem> BuildEmailOutboxTtlIndex() =>
        new(
            Builders<EmailOutboxItem>.IndexKeys.Ascending(i => i.CreatedAt),
            new CreateIndexOptions { Name = "createdAt_ttl", ExpireAfter = EmailOutboxTtl });

    /// <summary>Reserva do próximo item pelo Worker: situação e próxima tentativa.</summary>
    public static CreateIndexModel<EmailOutboxItem> BuildEmailOutboxClaimIndex() =>
        new(Builders<EmailOutboxItem>.IndexKeys
            .Ascending(i => i.Status)
            .Ascending(i => i.NextAttemptAt));

    /// <summary>Limites de reenvio (e-mails de um tipo por usuário desde uma data) e exclusão LGPD.</summary>
    public static CreateIndexModel<EmailOutboxItem> BuildEmailOutboxUserTypeIndex() =>
        new(Builders<EmailOutboxItem>.IndexKeys
            .Ascending(i => i.UserId)
            .Ascending(i => i.Type)
            .Descending(i => i.CreatedAt));

    /// <summary>
    /// Tempo que um token vencido continua no banco antes de o MongoDB removê-lo, para o link vencido
    /// ainda ser reconhecido como vencido (e não como inválido).
    /// </summary>
    public static readonly TimeSpan UserTokenRetentionAfterExpiry = TimeSpan.FromDays(7);

    /// <summary>Nome do índice TTL dos tokens.</summary>
    public const string UserTokenTtlIndexName = "expiresAt_ttl";

    /// <summary>Nome do índice único do hash dos tokens.</summary>
    public const string UserTokenHashIndexName = "tokenHash_unique";

    /// <summary>
    /// Índice TTL dos tokens: o MongoDB apaga cada token <see cref="UserTokenRetentionAfterExpiry"/>
    /// depois de <c>expiresAt</c>, usado ou não.
    /// </summary>
    public static CreateIndexModel<UserToken> BuildUserTokenTtlIndex() =>
        new(
            Builders<UserToken>.IndexKeys.Ascending(t => t.ExpiresAt),
            new CreateIndexOptions { Name = UserTokenTtlIndexName, ExpireAfter = UserTokenRetentionAfterExpiry });

    /// <summary>Busca do token pelo hash do link; único para que um hash nunca aponte para dois tokens.</summary>
    public static CreateIndexModel<UserToken> BuildUserTokenHashIndex() =>
        new(
            Builders<UserToken>.IndexKeys.Ascending(t => t.TokenHash),
            new CreateIndexOptions { Name = UserTokenHashIndexName, Unique = true });

    /// <summary>Invalidação dos tokens de um usuário por finalidade e exclusão LGPD.</summary>
    public static CreateIndexModel<UserToken> BuildUserTokenUserPurposeIndex() =>
        new(Builders<UserToken>.IndexKeys
            .Ascending(t => t.UserId)
            .Ascending(t => t.Purpose));

    /// <summary>Nome do índice único do controle de avisos de ausência por usuário.</summary>
    public const string UserInactivityNoticeUserIdIndexName = "userId_unique";

    /// <summary>
    /// Índice único sobre <c>userId</c>: um documento de controle por usuário. É ele que faz a
    /// reserva perdida de um aviso (upsert com o filtro sem casar) falhar com chave duplicada, em vez
    /// de criar um segundo documento.
    /// </summary>
    public static CreateIndexModel<UserInactivityNotice> BuildUserInactivityNoticeUserIdIndex() =>
        new(
            Builders<UserInactivityNotice>.IndexKeys.Ascending(n => n.UserId),
            new CreateIndexOptions { Name = UserInactivityNoticeUserIdIndexName, Unique = true });

    /// <summary>Nome do índice único parcial dos pedidos de exclusão ativos por usuário.</summary>
    public const string InactiveAccountDeletionActiveRequestIndexName = "userId_active_unique";

    /// <summary>
    /// Índice único sobre <c>userId</c> só nos pedidos ativos (<c>isActive: true</c>, isto é,
    /// <c>Pending</c> ou <c>Processing</c>): no máximo um pedido em andamento por usuário. Pedidos
    /// concluídos, cancelados ou com falha ficam fora do índice, então um novo pedido é aceito depois
    /// deles. O filtro é por igualdade a um booleano, aceito por qualquer versão do MongoDB.
    /// </summary>
    public static CreateIndexModel<InactiveAccountDeletionRequest> BuildInactiveAccountDeletionActiveRequestIndex() =>
        new(
            Builders<InactiveAccountDeletionRequest>.IndexKeys.Ascending(r => r.UserId),
            new CreateIndexOptions<InactiveAccountDeletionRequest>
            {
                Name = InactiveAccountDeletionActiveRequestIndexName,
                Unique = true,
                PartialFilterExpression = Builders<InactiveAccountDeletionRequest>.Filter.Eq(r => r.IsActive, true),
            });

    /// <summary>Reserva do próximo pedido pelo Worker e liberação dos presos: situação e data do pedido.</summary>
    public static CreateIndexModel<InactiveAccountDeletionRequest> BuildInactiveAccountDeletionClaimIndex() =>
        new(Builders<InactiveAccountDeletionRequest>.IndexKeys
            .Ascending(r => r.Status)
            .Ascending(r => r.RequestedAt));

    /// <summary>Pedidos de um usuário, do mais recente para o mais antigo.</summary>
    public static CreateIndexModel<InactiveAccountDeletionRequest> BuildInactiveAccountDeletionUserIndex() =>
        new(Builders<InactiveAccountDeletionRequest>.IndexKeys
            .Ascending(r => r.UserId)
            .Descending(r => r.RequestedAt));

    /// <summary>
    /// Coleções e índices do assistente financeiro (especificação 009). O documento de
    /// configurações e o prompt inicial são criados pela migração <c>20261201_01_AssistantDefaults</c>.
    /// </summary>
    private async Task CreateAssistantCollectionsAndIndexesAsync(List<string> collectionNames)
    {
        foreach (var name in new[]
        {
            AssistantConversationRepository.CollectionName,
            AssistantMessageRepository.CollectionName,
            AssistantPromptRepository.CollectionName,
            AssistantSettingsRepository.CollectionName,
            AssistantPendingActionRepository.CollectionName,
        })
        {
            if (!collectionNames.Contains(name))
            {
                await _database.CreateCollectionAsync(name);
            }
        }

        var conversations = _database.GetCollection<AssistantConversation>(AssistantConversationRepository.CollectionName);
        // Lista de conversas do usuário, da mais recente para a mais antiga
        await conversations.Indexes.CreateOneAsync(new CreateIndexModel<AssistantConversation>(
            Builders<AssistantConversation>.IndexKeys
                .Ascending(c => c.UserId)
                .Descending(c => c.LastMessageAt)
        ));
        // Retenção: conversas sem mensagem desde o prazo, de qualquer usuário
        await conversations.Indexes.CreateOneAsync(new CreateIndexModel<AssistantConversation>(
            Builders<AssistantConversation>.IndexKeys.Ascending(c => c.LastMessageAt)
        ));

        var messages = _database.GetCollection<AssistantMessage>(AssistantMessageRepository.CollectionName);
        // Histórico de uma conversa
        await messages.Indexes.CreateOneAsync(new CreateIndexModel<AssistantMessage>(
            Builders<AssistantMessage>.IndexKeys
                .Ascending(m => m.ConversationId)
                .Ascending(m => m.CreatedAt)
        ));
        // Cota do dia, exclusão LGPD e filtro por usuário no Backoffice
        await messages.Indexes.CreateOneAsync(new CreateIndexModel<AssistantMessage>(
            Builders<AssistantMessage>.IndexKeys
                .Ascending(m => m.UserId)
                .Ascending(m => m.CreatedAt)
        ));
        // Métricas do Dashboard por período, por avaliação e por status
        await messages.Indexes.CreateOneAsync(new CreateIndexModel<AssistantMessage>(
            Builders<AssistantMessage>.IndexKeys.Ascending(m => m.CreatedAt)
        ));
        await messages.Indexes.CreateOneAsync(new CreateIndexModel<AssistantMessage>(
            Builders<AssistantMessage>.IndexKeys
                .Ascending("feedback.rating")
                .Ascending(m => m.CreatedAt)
        ));
        await messages.Indexes.CreateOneAsync(new CreateIndexModel<AssistantMessage>(
            Builders<AssistantMessage>.IndexKeys
                .Ascending(m => m.Status)
                .Ascending(m => m.CreatedAt)
        ));
        await messages.Indexes.CreateOneAsync(BuildAssistantProcessingIndex());

        var prompts = _database.GetCollection<AssistantPrompt>(AssistantPromptRepository.CollectionName);
        await prompts.Indexes.CreateOneAsync(new CreateIndexModel<AssistantPrompt>(
            Builders<AssistantPrompt>.IndexKeys.Ascending(p => p.IsActive)
        ));
        await prompts.Indexes.CreateOneAsync(new CreateIndexModel<AssistantPrompt>(
            Builders<AssistantPrompt>.IndexKeys.Ascending(p => p.Version),
            new CreateIndexOptions { Unique = true }
        ));

        var pendingActions = _database.GetCollection<AssistantPendingAction>(AssistantPendingActionRepository.CollectionName);
        // Propostas do usuário por situação (confirmação, cancelamento e exclusão LGPD)
        await pendingActions.Indexes.CreateOneAsync(new CreateIndexModel<AssistantPendingAction>(
            Builders<AssistantPendingAction>.IndexKeys
                .Ascending(a => a.UserId)
                .Ascending(a => a.Status)
        ));
        // Retenção: propostas das conversas apagadas
        await pendingActions.Indexes.CreateOneAsync(new CreateIndexModel<AssistantPendingAction>(
            Builders<AssistantPendingAction>.IndexKeys.Ascending(a => a.ConversationId)
        ));
        await pendingActions.Indexes.CreateOneAsync(BuildAssistantPendingActionsTtlIndex());
    }

    /// <summary>Nome do índice TTL das propostas pendentes do assistente.</summary>
    public const string AssistantPendingActionsTtlIndexName = "expiresAt_pending_ttl";

    /// <summary>
    /// Índice TTL parcial sobre <c>expiresAt</c>: o MongoDB apaga sozinho a proposta que venceu ainda
    /// pendente. Confirmadas e canceladas ficam fora do filtro, para o cartão de confirmação mostrar a
    /// situação ao reabrir a conversa; elas saem com a conversa (retenção) ou com a conta (LGPD).
    /// </summary>
    public static CreateIndexModel<AssistantPendingAction> BuildAssistantPendingActionsTtlIndex() =>
        new(
            Builders<AssistantPendingAction>.IndexKeys.Ascending(a => a.ExpiresAt),
            new CreateIndexOptions<AssistantPendingAction>
            {
                Name = AssistantPendingActionsTtlIndexName,
                ExpireAfter = TimeSpan.Zero,
                PartialFilterExpression = new BsonDocument
                {
                    { "status", AssistantPendingActionStatus.Pending.ToString() },
                },
            });

    /// <summary>Nome do índice que permite uma única pergunta em andamento por usuário.</summary>
    public const string AssistantProcessingIndexName = "userId_processing_unique";

    /// <summary>
    /// Índice único parcial sobre <c>userId</c>, válido só para perguntas do usuário em andamento
    /// (<c>role = User</c> e <c>status = Processing</c>). Uma segunda pergunta simultânea do mesmo
    /// usuário falha na inserção com chave duplicada; a regra vale com qualquer número de instâncias.
    /// </summary>
    public static CreateIndexModel<AssistantMessage> BuildAssistantProcessingIndex() =>
        new(
            Builders<AssistantMessage>.IndexKeys.Ascending(m => m.UserId),
            new CreateIndexOptions<AssistantMessage>
            {
                Name = AssistantProcessingIndexName,
                Unique = true,
                PartialFilterExpression = new BsonDocument
                {
                    { "role", AssistantMessageRole.User.ToString() },
                    { "status", AssistantMessageStatus.Processing.ToString() },
                },
            });

    public async Task TestConnectionAsync()
    {
        // Run a ping command to verify connectivity
        try
        {
            var result = await _database.RunCommandAsync((Command<BsonDocument>)"{ping:1}");
        }
        catch (Exception ex)
        {
            // Throw full exception details to aid diagnostics (will be logged by caller)
            throw new Exception("MongoDB TestConnectionAsync failed: " + ex.ToString(), ex);
        }
    }

    public async Task RunMigrationsAsync()
    {
        var runner = new MigrationRunner(_database);
        var migrations = new IMigration[]
        {
            new Migration_20260326_01_Initial(),
            new Migration_20260416_01_CreditCards(),
            new Migration_20261201_01_AssistantDefaults()
        };

        await runner.RunAsync(migrations);
    }

    public async Task CreateIndexesAsync()
    {
        await CreateCollectionsAndIndexesAsync();
    }

    /// <summary>
    /// Prazo máximo de permanência dos arquivos de importação de fatura no banco.
    /// </summary>
    public static readonly TimeSpan InvoiceImportFilesTtl = TimeSpan.FromHours(24);

    /// <summary>
    /// Índice TTL dos arquivos de importação de fatura: o MongoDB apaga sozinho qualquer arquivo
    /// esquecido após <see cref="InvoiceImportFilesTtl"/>, sem depender do Worker.
    /// </summary>
    public static CreateIndexModel<MoneyManager.Domain.Entities.CreditCardInvoiceImportFile> BuildInvoiceImportFilesTtlIndex() =>
        new(
            Builders<MoneyManager.Domain.Entities.CreditCardInvoiceImportFile>.IndexKeys.Ascending(f => f.CreatedAt),
            new CreateIndexOptions { Name = "createdAt_ttl", ExpireAfter = InvoiceImportFilesTtl });

    /// <summary>
    /// Prazo máximo de permanência dos arquivos de importação de extrato no banco.
    /// </summary>
    public static readonly TimeSpan StatementImportFilesTtl = TimeSpan.FromHours(24);

    /// <summary>
    /// Índice TTL dos arquivos de importação de extrato: o MongoDB apaga sozinho qualquer arquivo
    /// esquecido após <see cref="StatementImportFilesTtl"/>, sem depender do Worker.
    /// </summary>
    public static CreateIndexModel<MoneyManager.Domain.Entities.AccountStatementImportFile> BuildStatementImportFilesTtlIndex() =>
        new(
            Builders<MoneyManager.Domain.Entities.AccountStatementImportFile>.IndexKeys.Ascending(f => f.CreatedAt),
            new CreateIndexOptions { Name = "createdAt_ttl", ExpireAfter = StatementImportFilesTtl });

    private static async Task DropIndexIfExistsAsync<T>(IMongoCollection<T> collection, string indexName)
    {
        try
        {
            await collection.Indexes.DropOneAsync(indexName);
        }
        catch (MongoCommandException ex) when (ex.CodeName == "IndexNotFound")
        {
            // Index doesn't exist yet; nothing to migrate.
        }
    }
}
