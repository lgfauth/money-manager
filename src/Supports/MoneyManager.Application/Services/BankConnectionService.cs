using Microsoft.Extensions.Logging;
using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.DTOs.Response;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Exceptions;
using MoneyManager.Domain.Interfaces;
using MoneyManager.Observability;

namespace MoneyManager.Application.Services;

public interface IBankConnectionService
{
    // Salva (criptografada) e valida a API key do Banco MCP do usuário.
    Task<SaveApiKeyResultDto> SaveBankMcpApiKeyAsync(string userId, string apiKey, CancellationToken ct);

    // Remove a API key do Banco MCP salva para o usuário. Só é permitido sem conexões bancárias.
    Task RemoveBankMcpApiKeyAsync(string userId, CancellationToken ct);

    // Lista as conexões disponíveis no workspace do Banco MCP para o usuário registrar.
    Task<BankMcpAvailableConnectionsResponseDto> GetAvailableConnectionsAsync(string userId, CancellationToken ct);

    // Registra uma conexão do Banco MCP para o usuário (por item_id).
    Task<BankConnectionResponseDto> RegisterConnectionAsync(string userId, string externalConnectionId, CancellationToken ct);

    // Busca accounts disponíveis de uma conexão Connected (para tela de seleção do onboarding).
    Task<BankMcpAvailableAccountsResponseDto> GetConnectionAccountsAsync(string userId, string connectionId, CancellationToken ct);

    // Salva seleção de contas + estratégia de dados + dispara primeiro sync.
    Task<BankConnectionResponseDto> CompleteOnboardingAsync(string userId, string connectionId, CompleteOnboardingRequestDto request, CancellationToken ct);

    // Lista conexões ativas do usuário.
    Task<IReadOnlyList<BankConnectionResponseDto>> GetUserConnectionsAsync(string userId, CancellationToken ct);

    // Desvincula uma conta/cartão específico do banco conectado.
    Task<UnlinkAccountResponseDto> UnlinkAccountAsync(string userId, string accountId, CancellationToken ct);

    // Desconecta um banco inteiro (item_id), revogando consentimento e removendo vínculo local.
    Task<DisconnectBankResponseDto> DisconnectBankAsync(string userId, string itemId, CancellationToken ct);

    // Sync manual disparado pelo usuário (botão "atualizar agora").
    Task SyncNowAsync(string userId, string connectionId, CancellationToken ct);

    // Sync periódico — chamado pelo worker. Processa todas as conexões ativas.
    Task SyncAllActiveConnectionsAsync(CancellationToken ct);
}

public class BankConnectionService : IBankConnectionService
{
    // Janela de sobreposição do sync incremental: cada busca retrocede este número de dias
    // a partir do LastSyncAt. Compensa transações retrodatadas pelo Open Finance — postadas
    // com data anterior ao momento em que ficam disponíveis para consulta. O Banco MCP só
    // atualiza os dados da instituição de tempos em tempos, enquanto o LastSyncAt avança a
    // cada execução nossa: a janela precisa cobrir esse atraso, senão a transação nunca entra.
    // O dedup por ExternalId evita reinserção.
    private const int SyncLookbackDays = 10;

    // Janela de sobreposição para cartões de crédito. Transações de cartão chegam ao Open
    // Finance com atraso de dias (às vezes só perto do fechamento da fatura), mas com a data
    // original da compra — com uma janela de poucos dias elas caíam antes do "from" e nunca eram
    // importadas, deixando as faturas sem transações. 62 dias cobrem a fatura aberta e a
    // anterior; o dedup por ExternalId mantém o reprocessamento idempotente.
    private const int CreditCardSyncLookbackDays = 62;

    // Categoria Open Finance "Credit card payment": no cartão, é o pagamento da fatura anterior
    // (ex.: "Pagamento recebido" no Nubank), não uma compra. O pagamento é tratado pelo fluxo de
    // faturas (SyncPaymentStatusFromBankAsync); importá-lo lançava o valor como dívida na fatura.
    private const string CreditCardPaymentCategoryId = "05100000";

    private readonly IUnitOfWork _unitOfWork;
    private readonly IBankMcpClient _bankMcpClient;
    private readonly ISubscriptionService _subscriptionService;
    private readonly IAccountService _accountService;
    private readonly ICreditCardService _creditCardService;
    private readonly ICreditCardInvoiceService _creditCardInvoiceService;
    private readonly ITransactionService _transactionService;
    private readonly ICreditCardTransactionService _creditCardTransactionService;
    private readonly IRecurringTransactionService _recurringTransactionService;
    private readonly IOpenBankingCategoryMigrationService _categoryMigrationService;
    private readonly IEncryptionService _encryptionService;
    private readonly IProcessLogger _processLogger;
    private readonly ILogger<BankConnectionService> _logger;

    public BankConnectionService(
        IUnitOfWork unitOfWork,
        IBankMcpClient bankMcpClient,
        ISubscriptionService subscriptionService,
        IAccountService accountService,
        ICreditCardService creditCardService,
        ICreditCardInvoiceService creditCardInvoiceService,
        ITransactionService transactionService,
        ICreditCardTransactionService creditCardTransactionService,
        IRecurringTransactionService recurringTransactionService,
        IOpenBankingCategoryMigrationService categoryMigrationService,
        IEncryptionService encryptionService,
        IProcessLogger processLogger,
        ILogger<BankConnectionService> logger)
    {
        _unitOfWork = unitOfWork;
        _bankMcpClient = bankMcpClient;
        _subscriptionService = subscriptionService;
        _accountService = accountService;
        _creditCardService = creditCardService;
        _creditCardInvoiceService = creditCardInvoiceService;
        _transactionService = transactionService;
        _creditCardTransactionService = creditCardTransactionService;
        _recurringTransactionService = recurringTransactionService;
        _categoryMigrationService = categoryMigrationService;
        _encryptionService = encryptionService;
        _processLogger = processLogger;
        _logger = logger;
    }

    public async Task<SaveApiKeyResultDto> SaveBankMcpApiKeyAsync(string userId, string apiKey, CancellationToken ct)
    {
        await _subscriptionService.EnsurePremiumAccessAsync(userId);

        // Keys coladas costumam vir com espaço/quebra de linha no fim — o header Authorization
        // rejeitaria o valor e o erro se disfarçaria de "key inválida".
        apiKey = apiKey?.Trim() ?? string.Empty;
        if (apiKey.Length == 0)
            throw new InvalidOperationException("API key do Banco MCP não informada.");

        BankMcpListConnectionsResult connections;
        try
        {
            connections = await _bankMcpClient.ListConnectionsAsync(apiKey, ct);
        }
        catch (BankMcpKeyExpiredException ex)
        {
            _logger.LogWarning(ex,
                "Banco MCP rejeitou a API key (401) na validação para usuário {UserId}", userId);
            throw new InvalidOperationException(
                "API key do Banco MCP inválida ou sem permissão. Verifique e tente novamente.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "Falha ao validar API key do Banco MCP para usuário {UserId}: {ErrorType} - {ErrorMessage}",
                userId, ex.GetType().Name, ex.Message);
            throw new InvalidOperationException(
                "API key do Banco MCP inválida ou sem permissão. Verifique e tente novamente.");
        }

        var user = await _unitOfWork.Users.GetByIdAsync(userId)
            ?? throw new KeyNotFoundException("Usuário não encontrado");

        user.BankMcpApiKey = _encryptionService.Encrypt(apiKey);
        user.BankMcpKeyExpiredAt = null;
        await _unitOfWork.Users.UpdateAsync(user);
        await _unitOfWork.SaveChangesAsync();

        _logger.LogInformation(
            "API key do Banco MCP salva para usuário {UserId} - {Count} conexão(ões) disponível(is)",
            userId, connections.Count);

        return new SaveApiKeyResultDto
        {
            IsValid = true,
            AvailableConnections = connections.Count
        };
    }

    public async Task RemoveBankMcpApiKeyAsync(string userId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        // Sem a chave, o Worker não sincroniza nem é possível revogar o consentimento das conexões
        var connections = await _unitOfWork.BankConnections.GetByUserIdAsync(userId);
        if (connections.Any())
            throw new InvalidOperationException(
                "Desconecte seus bancos antes de remover a API key do Banco MCP.");

        var user = await _unitOfWork.Users.GetByIdAsync(userId)
            ?? throw new KeyNotFoundException("Usuário não encontrado");

        if (string.IsNullOrEmpty(user.BankMcpApiKey) && !user.BankMcpKeyExpiredAt.HasValue)
            return;

        user.BankMcpApiKey = null;
        user.BankMcpKeyExpiredAt = null;
        await _unitOfWork.Users.UpdateAsync(user);
        await _unitOfWork.SaveChangesAsync();

        _logger.LogInformation("API key do Banco MCP removida para usuário {UserId}", userId);
    }

    public async Task<BankMcpAvailableConnectionsResponseDto> GetAvailableConnectionsAsync(string userId, CancellationToken ct)
    {
        await _subscriptionService.EnsurePremiumAccessAsync(userId);
        var user = await _unitOfWork.Users.GetByIdAsync(userId)
            ?? throw new KeyNotFoundException("Usuário não encontrado");

        if (user.BankMcpKeyExpiredAt.HasValue)
        {
            return new BankMcpAvailableConnectionsResponseDto
            {
                HasApiKey = true,
                ApiKeyExpired = true,
                Connections = [],
                AddConnectionUrl = string.Empty
            };
        }

        if (string.IsNullOrEmpty(user.BankMcpApiKey))
        {
            return new BankMcpAvailableConnectionsResponseDto
            {
                HasApiKey = false,
                ApiKeyExpired = false,
                Connections = [],
                AddConnectionUrl = string.Empty
            };
        }

        var apiKey = _encryptionService.Decrypt(user.BankMcpApiKey);

        BankMcpListConnectionsResult result;
        try
        {
            result = await _bankMcpClient.ListConnectionsAsync(apiKey, ct);
        }
        catch (BankMcpKeyExpiredException)
        {
            // Chave revogada/expirada antes de o Worker marcar: registra agora para a tela
            // pedir uma nova chave, em vez de propagar um 401 que derrubaria a sessão do usuário.
            _logger.LogWarning(
                "Banco MCP rejeitou a API key ao listar conexões do usuário {UserId} - marcando como expirada",
                userId);

            user.BankMcpKeyExpiredAt = DateTime.UtcNow;
            await _unitOfWork.Users.UpdateAsync(user);
            await _unitOfWork.SaveChangesAsync();

            return new BankMcpAvailableConnectionsResponseDto
            {
                HasApiKey = true,
                ApiKeyExpired = true,
                Connections = [],
                AddConnectionUrl = string.Empty
            };
        }

        var existingConnections = await _unitOfWork.BankConnections.GetByUserIdAsync(userId);
        var existingDict = existingConnections.ToDictionary(c => c.ExternalConnectionId);

        return new BankMcpAvailableConnectionsResponseDto
        {
            HasApiKey = true,
            ApiKeyExpired = false,
            AddConnectionUrl = result.AddConnectionUrl,
            Connections = result.Connections.Select(c =>
            {
                existingDict.TryGetValue(c.ItemId, out var existingConn);
                var isPendingSetup = existingConn is not null
                    && !existingConn.SelectedAccounts.Any(s => s.MoneyManagerAccountId is not null);

                return new BankMcpConnectionDto
                {
                    ItemId = c.ItemId,
                    ConnectorId = c.ConnectorId,
                    ConnectorName = c.ConnectorName,
                    Status = c.Status,
                    AlreadyRegistered = existingConn is not null && !isPendingSetup,
                    PendingSetup = isPendingSetup,
                    PendingConnectionId = isPendingSetup ? existingConn!.Id : null
                };
            }).ToList()
        };
    }

    public async Task<BankConnectionResponseDto> RegisterConnectionAsync(string userId, string externalConnectionId, CancellationToken ct)
    {
        await _subscriptionService.EnsurePremiumAccessAsync(userId);
        var apiKey = await GetDecryptedApiKeyAsync(userId, ct);

        var existing = await _unitOfWork.BankConnections.GetByExternalConnectionIdAsync(userId, externalConnectionId);
        if (existing is not null)
            throw new InvalidOperationException("Esta conexão bancária já está registrada");

        // Valida status no Banco MCP antes de registrar.
        var status = await _bankMcpClient.GetConnectionStatusAsync(apiKey, externalConnectionId, ct);
        if (status.Status is "LOGIN_ERROR" or "WAITING_USER_INPUT")
            throw new InvalidOperationException(
                $"Conexão com status inválido no Banco MCP: {status.Status}. Reconecte o banco antes de continuar.");

        // Busca nome do banco via accounts (campo "bank", não "name").
        var accounts = await _bankMcpClient.ListAccountsAsync(apiKey, externalConnectionId, ct);
        var institutionName = accounts.FirstOrDefault()?.DisplayName ?? "Banco";
        var connectorId = accounts.FirstOrDefault()?.ConnectorId ?? string.Empty;

        var connection = new BankConnection
        {
            UserId = userId,
            ExternalConnectionId = externalConnectionId,
            ConnectorId = connectorId,
            InstitutionName = institutionName,
            Status = BankConnectionStatus.Connected,
            ConnectedAt = DateTime.UtcNow
        };

        await _unitOfWork.BankConnections.AddAsync(connection);
        await _unitOfWork.SaveChangesAsync();

        _logger.LogInformation(
            "Conexão {ExternalConnectionId} ({InstitutionName}) registrada para usuário {UserId}",
            externalConnectionId, institutionName, userId);

        return MapToDto(connection);
    }

    public async Task<BankMcpAvailableAccountsResponseDto> GetConnectionAccountsAsync(string userId, string connectionId, CancellationToken ct)
    {
        var apiKey = await GetDecryptedApiKeyAsync(userId, ct);

        var connection = await _unitOfWork.BankConnections.GetByUserIdAndIdAsync(userId, connectionId)
            ?? throw new KeyNotFoundException("Conexão não encontrada");

        if (connection.Status == BankConnectionStatus.Error)
            throw new InvalidOperationException("Conexão com erro — reconecte o banco");

        var accounts = await _bankMcpClient.ListAccountsAsync(apiKey, connection.ExternalConnectionId, ct);

        return new BankMcpAvailableAccountsResponseDto
        {
            ConnectionId = connectionId,
            Accounts = accounts.Select(a => new BankMcpAccountDto
            {
                AccountId = a.AccountId,
                Type = a.Type,
                Subtype = a.Subtype,
                DisplayName = a.DisplayName, // campo "bank" da API
                Number = a.Number,
                Balance = a.Balance
            }).ToList()
        };
    }

    public async Task<BankConnectionResponseDto> CompleteOnboardingAsync(
        string userId, string connectionId, CompleteOnboardingRequestDto request, CancellationToken ct)
    {
        var apiKey = await GetDecryptedApiKeyAsync(userId, ct);

        _processLogger.AddStep("Iniciando onboarding de conexão bancária", new Dictionary<string, object?>
        {
            ["userId"] = userId,
            ["connectionId"] = connectionId,
            ["strategy"] = request.Strategy.ToString()
        });

        var connection = await _unitOfWork.BankConnections.GetByUserIdAndIdAsync(userId, connectionId)
            ?? throw new KeyNotFoundException("Conexão não encontrada");

        // Salva mapeamentos de contas.
        connection.SelectedAccounts = request.AccountMappings.Select(m => new SelectedBankAccount
        {
            ExternalAccountId = m.ExternalAccountId,
            Type = m.ExternalAccountType,
            Subtype = m.ExternalAccountSubtype,
            Number = m.ExternalAccountNumber,
            BankName = m.BankName,
            MoneyManagerAccountId = m.MoneyManagerAccountId,
            MoneyManagerEntityType = m.MoneyManagerEntityType
        }).ToList();

        connection.OnboardingStrategy = request.Strategy;

        // Atualiza ExternalAccountId nas Accounts do MoneyManager mapeadas.
        foreach (var mapping in request.AccountMappings)
        {
            if (!string.Equals(mapping.MoneyManagerEntityType, "Account", StringComparison.Ordinal))
                continue;

            var account = await _unitOfWork.Accounts.GetByIdAsync(mapping.MoneyManagerAccountId);
            if (account is null || account.UserId != userId) continue;

            account.ExternalAccountId = mapping.ExternalAccountId;
            await _unitOfWork.Accounts.UpdateAsync(account);

            var disabledCount = await _recurringTransactionService
                .DeactivateActiveByAccountAsync(userId, account.Id);

            _logger.LogInformation(
                "Onboarding bancário: {Count} recorrente(s) desativada(s) para a conta {AccountId}",
                disabledCount,
                account.Id);
        }

        // Aplica estratégia de dados históricos.
        if (request.Strategy == OnboardingStrategy.CleanSlate)
        {
            await ApplyCleanSlateAsync(userId, ct);
            connection.CutoffDate = DateTime.UtcNow.AddMonths(-12);
        }
        else
        {
            var cutoff = request.CustomCutoffDate ?? await CalculateCutoffDateAsync(userId, ct);
            connection.CutoffDate = cutoff;
        }

        await _unitOfWork.BankConnections.UpdateAsync(connection);
        await _unitOfWork.SaveChangesAsync();

        // Migra as categorias do usuário para o padrão Open Banking imediatamente após o
        // link bem-sucedido — o flag HasMigratedOpenBankingCategories garante idempotência.
        var categoriesMigrated = await _categoryMigrationService
            .MigrateUserToOpenBankingCategoriesAsync(userId);

        // Primeiro sync imediato.
        await SyncConnectionAsync(connection, apiKey, ct);

        _processLogger.AddStep("Onboarding concluído", new Dictionary<string, object?>
        {
            ["connectionId"] = connectionId,
            ["accountsMapped"] = request.AccountMappings.Count,
            ["categoriesMigrated"] = categoriesMigrated
        });

        var dto = MapToDto(connection);
        dto.CategoriesMigrated = categoriesMigrated;
        return dto;
    }

    public async Task<IReadOnlyList<BankConnectionResponseDto>> GetUserConnectionsAsync(string userId, CancellationToken ct)
    {
        var connections = await _unitOfWork.BankConnections.GetByUserIdAsync(userId);
        return connections.Select(MapToDto).ToList();
    }

    public async Task<UnlinkAccountResponseDto> UnlinkAccountAsync(string userId, string accountId, CancellationToken ct)
    {
        return await UnlinkAccountInternalAsync(userId, accountId, ct, triggerAutoDisconnect: true);
    }

    public async Task<DisconnectBankResponseDto> DisconnectBankAsync(string userId, string itemId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        var connection = await _unitOfWork.BankConnections.GetByExternalConnectionIdAsync(userId, itemId);
        if (connection is null)
        {
            // Compatibilidade transitória: permite receber o Id local da conexão.
            connection = await _unitOfWork.BankConnections.GetByUserIdAndIdAsync(userId, itemId);
        }

        if (connection is null)
            throw new KeyNotFoundException("Conexão não encontrada");

        var apiKey = await GetDecryptedApiKeyAsync(userId, ct);

        _logger.LogInformation(
            "Iniciando desconexão total do banco {ItemId} para usuário {UserId}",
            connection.ExternalConnectionId,
            userId);

        try
        {
            await _bankMcpClient.DisconnectAsync(apiKey, connection.ExternalConnectionId, ct);
            _logger.LogInformation(
                "Consentimento revogado no Banco MCP para item {ItemId} do usuário {UserId}",
                connection.ExternalConnectionId,
                userId);
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Falha ao revogar consentimento no Banco MCP para item {ItemId} do usuário {UserId}",
                connection.ExternalConnectionId,
                userId);

            throw new InvalidOperationException("Falha ao revogar consentimento no Open Finance. Nenhuma alteração local foi aplicada.");
        }

        var linkedAccountIds = connection.SelectedAccounts
            .Where(s => !string.IsNullOrWhiteSpace(s.MoneyManagerAccountId))
            .Select(s => s.MoneyManagerAccountId!)
            .Distinct()
            .ToList();

        foreach (var linkedAccountId in linkedAccountIds)
        {
            await UnlinkAccountInternalAsync(userId, linkedAccountId, ct, triggerAutoDisconnect: false);
        }

        await _unitOfWork.BankConnections.DeleteAsync(connection.Id);
        await _unitOfWork.SaveChangesAsync();

        _logger.LogInformation(
            "Conexão bancária {ItemId} removida fisicamente para usuário {UserId}",
            connection.ExternalConnectionId,
            userId);

        return new DisconnectBankResponseDto
        {
            ItemId = connection.ExternalConnectionId,
            Success = true,
            UnlinkedAccountsCount = linkedAccountIds.Count
        };
    }

    private async Task<UnlinkAccountResponseDto> UnlinkAccountInternalAsync(
        string userId,
        string accountId,
        CancellationToken ct,
        bool triggerAutoDisconnect)
    {
        ct.ThrowIfCancellationRequested();

        var connections = (await _unitOfWork.BankConnections.GetByUserIdAsync(userId)).ToList();

        var match = connections
            .Select(c => new
            {
                Connection = c,
                Selected = c.SelectedAccounts.FirstOrDefault(s =>
                    string.Equals(s.MoneyManagerAccountId, accountId, StringComparison.Ordinal))
            })
            .FirstOrDefault(x => x.Selected is not null)
            ?? throw new KeyNotFoundException("Conta/cartão não está vinculado a nenhuma conexão bancária");

        var connection = match.Connection;
        var selected = match.Selected!;
        var entityType = selected.MoneyManagerEntityType;
        var hasDeactivatedRecurrences = false;

        if (string.Equals(entityType, "Account", StringComparison.Ordinal))
        {
            var account = await _unitOfWork.Accounts.GetByIdAsync(accountId);
            if (account is null || account.UserId != userId || account.IsDeleted)
                throw new KeyNotFoundException("Conta não encontrada");

            account.ExternalAccountId = null;
            account.UpdatedAt = DateTime.UtcNow;
            await _unitOfWork.Accounts.UpdateAsync(account);

            hasDeactivatedRecurrences = await HasDeactivatedRecurrencesAsync(userId, accountId);
        }
        else if (string.Equals(entityType, "CreditCard", StringComparison.Ordinal))
        {
            var creditCard = await _unitOfWork.CreditCards.GetByIdAsync(accountId);
            if (creditCard is null || creditCard.UserId != userId || creditCard.IsDeleted)
                throw new KeyNotFoundException("Cartão não encontrado");

            creditCard.UpdatedAt = DateTime.UtcNow;
            await _unitOfWork.CreditCards.UpdateAsync(creditCard);
        }
        else
        {
            throw new InvalidOperationException($"Tipo de entidade não suportado para desvínculo: {entityType}");
        }

        connection.SelectedAccounts = connection.SelectedAccounts
            .Where(s => !string.Equals(s.MoneyManagerAccountId, accountId, StringComparison.Ordinal))
            .ToList();
        connection.UpdatedAt = DateTime.UtcNow;

        await _unitOfWork.BankConnections.UpdateAsync(connection);
        await _unitOfWork.SaveChangesAsync();

        _logger.LogInformation(
            "Conta/cartão {AccountId} desvinculado do item {ItemId} para usuário {UserId}",
            accountId,
            connection.ExternalConnectionId,
            userId);

        var hasLinkedAccounts = connection.SelectedAccounts.Any(s =>
            !string.IsNullOrWhiteSpace(s.MoneyManagerAccountId));

        if (triggerAutoDisconnect && !hasLinkedAccounts)
        {
            _logger.LogInformation(
                "Item {ItemId} sem contas/cartões vinculados após unlink; iniciando desconexão total",
                connection.ExternalConnectionId);

            await DisconnectBankAsync(userId, connection.ExternalConnectionId, ct);
        }

        return new UnlinkAccountResponseDto
        {
            AccountId = accountId,
            ItemId = connection.ExternalConnectionId,
            Success = true,
            HasDeactivatedRecurrences = hasDeactivatedRecurrences
        };
    }

    private async Task<bool> HasDeactivatedRecurrencesAsync(string userId, string accountId)
    {
        var recurrences = await _unitOfWork.RecurringTransactions.GetAllAsync();

        return recurrences.Any(r =>
            r.UserId == userId
            && r.AccountId == accountId
            && !r.IsDeleted
            && !r.IsActive);
    }

    public async Task SyncNowAsync(string userId, string connectionId, CancellationToken ct)
    {
        var connection = await _unitOfWork.BankConnections.GetByUserIdAndIdAsync(userId, connectionId)
            ?? throw new KeyNotFoundException("Conexão não encontrada");

        if (connection.Status != BankConnectionStatus.Connected)
            throw new InvalidOperationException("Conexão não está ativa");

        var apiKey = await GetDecryptedApiKeyAsync(userId, ct);
        await SyncConnectionAsync(connection, apiKey, ct);
    }

    public async Task SyncAllActiveConnectionsAsync(CancellationToken ct)
    {
        var connections = await _unitOfWork.BankConnections.GetAllConnectedAsync();

        _processLogger.AddStep("Iniciando sync bancário periódico",
            new Dictionary<string, object?> { ["totalConexoes"] = connections.Count() });

        foreach (var connection in connections)
        {
            try
            {
                string apiKey;
                try
                {
                    apiKey = await GetDecryptedApiKeyAsync(connection.UserId, ct);
                }
                catch (InvalidOperationException)
                {
                    _logger.LogWarning(
                        "Usuário {UserId} sem API key configurada - pulando conexão {ConnectionId}",
                        connection.UserId, connection.Id);
                    continue;
                }

                await SyncConnectionAsync(connection, apiKey, ct);
            }
            catch (BankMcpKeyExpiredException)
            {
                _logger.LogWarning(
                    "API key do Banco MCP expirada para usuário {UserId} - marcando e notificando",
                    connection.UserId);

                var user = await _unitOfWork.Users.GetByIdAsync(connection.UserId);
                if (user is not null)
                {
                    user.BankMcpKeyExpiredAt = DateTime.UtcNow;
                    await _unitOfWork.Users.UpdateAsync(user);
                }

                var userConnections = await _unitOfWork.BankConnections.GetByUserIdAsync(connection.UserId);
                foreach (var userConnection in userConnections)
                {
                    userConnection.MarkError();
                    await _unitOfWork.BankConnections.UpdateAsync(userConnection);
                }

                await _unitOfWork.SaveChangesAsync();
                continue;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex,
                    "Erro ao sincronizar conexão {ConnectionId} do usuário {UserId}",
                    connection.Id, connection.UserId);
                // Não propaga — uma conexão com erro não interrompe as demais.
            }
        }

        _processLogger.AddStep("Sync bancário periódico finalizado");
    }

    // ── Métodos privados ───────────────────────────────────────────────────

    private async Task SyncConnectionAsync(BankConnection connection, string apiKey, CancellationToken ct)
    {
        var bankAccounts = await _bankMcpClient.ListAccountsAsync(apiKey, connection.ExternalConnectionId, ct);
        var bankAccountsByExternalId = bankAccounts.ToDictionary(a => a.AccountId);

        var mappedAccounts = connection.SelectedAccounts
            .Where(s => s.MoneyManagerAccountId is not null)
            .ToList();

        // Mapa OpenBankingCategoryId -> CategoryId do usuário, carregado uma única vez por sync.
        var userCategories = await _unitOfWork.Categories.GetByUserIdAsync(connection.UserId);
        var categoryMap = userCategories
            .Where(c => !c.IsDeleted && !string.IsNullOrEmpty(c.OpenBankingCategoryId))
            .ToDictionary(c => c.OpenBankingCategoryId!, c => c.Id);

        foreach (var selected in mappedAccounts)
        {
            try
            {
                var isCreditCard = string.Equals(selected.MoneyManagerEntityType, "CreditCard", StringComparison.Ordinal);
                CreditCard? creditCard = null;

                if (isCreditCard)
                {
                    // Corrige ClosingDay/BillingDueDay e atualiza a fatura aberta a partir dos dados
                    // do banco ANTES de importar transações: caso contrário, as transações importadas
                    // abaixo seriam associadas usando um ClosingDay desatualizado, divergindo da fatura
                    // que este método mantém como "Aberta" — deixando-a sem transações vinculadas.
                    if (string.Equals(selected.Type, "CREDIT", StringComparison.Ordinal))
                        await UpdateCreditCardFromSyncAsync(connection.UserId, apiKey, selected, bankAccountsByExternalId, ct);

                    creditCard = await _unitOfWork.CreditCards.GetByIdAsync(selected.MoneyManagerAccountId!);
                    if (creditCard == null || creditCard.UserId != connection.UserId || creditCard.IsDeleted)
                    {
                        _logger.LogWarning(
                            "Cartão {AccountId} não encontrado para sincronização de transações",
                            selected.MoneyManagerAccountId);
                        continue;
                    }
                }

                // No sync incremental, retrocede a janela para capturar transações retrodatadas;
                // no primeiro sync (sem LastSyncAt), parte do cutoff da conexão.
                var since = selected.LastSyncAt is { } lastSyncAt
                    ? lastSyncAt.AddDays(-(isCreditCard ? CreditCardSyncLookbackDays : SyncLookbackDays))
                    : connection.CutoffDate ?? DateTime.UtcNow.AddMonths(-12);

                // A janela ampliada do cartão não pode retroceder além do cutoff escolhido no onboarding.
                if (connection.CutoffDate is { } cutoff && since < cutoff)
                    since = cutoff;
                var page = 1;
                var imported = 0;
                var fetchedExternalIds = new HashSet<string>(StringComparer.Ordinal);

                // Transações de fatura importada ainda não conciliadas com o banco: o sync as adota
                // em vez de criar outra (cartão vinculado ao Open Finance depois da importação).
                var reconciliationCandidates = creditCard is not null
                    ? await LoadInvoiceImportReconciliationCandidatesAsync(connection.UserId, creditCard.Id)
                    : [];

                // Mesmo tratamento para contas: transações da importação de extrato ainda não
                // conciliadas (conta vinculada ao Open Finance depois da importação).
                var statementImportCandidates = creditCard is null
                    ? await LoadStatementImportReconciliationCandidatesAsync(
                        connection.UserId, selected.MoneyManagerAccountId!, since)
                    : [];

                // Pagina até buscar todas as transações do período.
                while (true)
                {
                    var result = await _bankMcpClient.ListTransactionsAsync(
                        apiKey,
                        selected.ExternalAccountId,
                        since,
                        DateTime.UtcNow,
                        page,
                        pageSize: 500,
                        ct);

                    foreach (var tx in result.Results)
                    {
                        fetchedExternalIds.Add(tx.Id);

                        // Compras da fatura aberta do cartão vêm como PENDING até o fechamento —
                        // ignorá-las deixava a fatura corrente sempre sem transações.
                        var importable = tx.Status == "POSTED" || (creditCard is not null && tx.Status == "PENDING");
                        if (!importable)
                            continue;

                        if (creditCard is not null && tx.CategoryId == CreditCardPaymentCategoryId)
                            continue;

                        if (creditCard is not null)
                            await UpsertCreditCardTransactionAsync(connection.UserId, creditCard, tx, categoryMap, reconciliationCandidates, ct);
                        else
                            await UpsertTransactionAsync(
                                connection.UserId, selected.MoneyManagerAccountId!, tx, categoryMap, statementImportCandidates, ct);

                        imported++;
                    }

                    if (page >= result.TotalPages) break;
                    page++;
                }

                if (creditCard is not null)
                    await RemoveObsoleteCreditCardTransactionsAsync(connection.UserId, creditCard.Id, since, fetchedExternalIds);

                if (string.Equals(selected.Type, "BANK", StringComparison.Ordinal))
                    await UpdateBankAccountBalanceAsync(connection.UserId, selected, bankAccountsByExternalId);

                selected.LastSyncAt = DateTime.UtcNow;

                _logger.LogInformation(
                    "Conta {AccountId} ({BankName}) sincronizada: {Count} transações para usuário {UserId}",
                    selected.ExternalAccountId, selected.BankName, imported, connection.UserId);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Erro ao sincronizar conta {AccountId}", selected.ExternalAccountId);
            }
        }

        connection.LastSyncAt = DateTime.UtcNow;
        connection.UpdatedAt = DateTime.UtcNow;
        await _unitOfWork.BankConnections.UpdateAsync(connection);
        await _unitOfWork.SaveChangesAsync();
    }

    private async Task UpdateBankAccountBalanceAsync(
        string userId,
        SelectedBankAccount selected,
        IReadOnlyDictionary<string, BankMcpAccount> bankAccountsByExternalId)
    {
        if (!bankAccountsByExternalId.TryGetValue(selected.ExternalAccountId, out var bankAccount))
            return;

        var account = await _unitOfWork.Accounts.GetByIdAsync(selected.MoneyManagerAccountId!);
        if (account is null || account.UserId != userId || account.IsDeleted)
            return;

        var delta = bankAccount.Balance - account.Balance;
        if (delta == 0m)
            return;

        await _accountService.UpdateBalanceAsync(userId, selected.MoneyManagerAccountId!, delta);
    }

    private async Task UpdateCreditCardFromSyncAsync(
        string userId,
        string apiKey,
        SelectedBankAccount selected,
        IReadOnlyDictionary<string, BankMcpAccount> bankAccountsByExternalId,
        CancellationToken ct)
    {
        if (!bankAccountsByExternalId.TryGetValue(selected.ExternalAccountId, out var mcpCard))
            return;

        var openBill = await _bankMcpClient.GetOpenBillAsync(apiKey, selected.ExternalAccountId, ct);

        var dueDay = openBill?.DueDate?.Day ?? mcpCard.BalanceDueDate?.Day;
        var closingDay = openBill?.CloseDate?.Day;
        if (!closingDay.HasValue && dueDay.HasValue)
            closingDay = Math.Max(dueDay.Value - 7, 1);

        await _creditCardService.UpdateFromBankSyncAsync(
            userId,
            selected.MoneyManagerAccountId!,
            new UpdateCreditCardFromSyncDto
            {
                Limit = mcpCard.CreditLimit,
                AvailableLimit = mcpCard.AvailableCreditLimit,
                Brand = mcpCard.Brand,
                DueDay = dueDay,
                ClosingDay = closingDay
            },
            ct);

        // Faturas fechadas/vencidas ficavam presas indefinidamente porque o sync só olhava a
        // fatura aberta atual (abaixo): nada marcava como Paid quando o banco confirmava o
        // pagamento de uma fatura antiga. Isolado em try/catch para não interromper a atualização
        // da fatura aberta caso o Banco MCP falhe nesta chamada adicional.
        try
        {
            var closedBills = await _bankMcpClient.ListCreditCardBillsAsync(apiKey, selected.ExternalAccountId, ct);
            var markedPaid = await _creditCardInvoiceService.SyncPaymentStatusFromBankAsync(
                userId, selected.MoneyManagerAccountId!, closedBills.Results, ct);

            if (markedPaid > 0)
            {
                _logger.LogInformation(
                    "{Count} fatura(s) do cartão {AccountId} marcada(s) como paga(s) via sincronização bancária",
                    markedPaid, selected.ExternalAccountId);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "Erro ao sincronizar status de pagamento de faturas fechadas para account {ExternalAccountId}",
                selected.ExternalAccountId);
        }

        if (openBill is null)
        {
            _logger.LogInformation(
                "Banco não expõe fatura aberta para account {ExternalAccountId} no momento",
                selected.ExternalAccountId);
            return;
        }

        if (!openBill.DueDate.HasValue)
        {
            _logger.LogInformation(
                "Fatura aberta sem due_date para account {ExternalAccountId}; atualização da fatura ignorada",
                selected.ExternalAccountId);
            return;
        }

        await _creditCardInvoiceService.UpdateOrCreateOpenInvoiceAsync(
            userId,
            selected.MoneyManagerAccountId!,
            new UpdateOpenInvoiceFromSyncDto
            {
                TotalAmount = openBill.TotalAmount,
                DueDate = openBill.DueDate.Value,
                CloseDate = openBill.CloseDate
            },
            ct);
    }

    private async Task<string> GetDecryptedApiKeyAsync(string userId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        var user = await _unitOfWork.Users.GetByIdAsync(userId)
            ?? throw new KeyNotFoundException("Usuário não encontrado");

        if (string.IsNullOrEmpty(user.BankMcpApiKey))
            throw new InvalidOperationException(
                "API key do Banco MCP não configurada. Configure nas configurações da conta.");

        return _encryptionService.Decrypt(user.BankMcpApiKey);
    }

    private async Task UpsertTransactionAsync(
        string userId, string accountId, BankMcpTransaction tx,
        IDictionary<string, string> categoryMap, List<Transaction> statementImportCandidates, CancellationToken ct)
    {
        var existing = await _unitOfWork.Transactions.GetByExternalIdAsync(userId, tx.Id);

        // Lançamento já cadastrado pela importação de extrato: adota a transação existente, sem criar
        // outra nem mexer no saldo (a importação já aplicou o efeito na conta).
        if (existing is null
            && StatementImportReconciliation.FindMatch(statementImportCandidates, tx) is { } imported)
        {
            statementImportCandidates.Remove(imported);
            await AdoptStatementImportTransactionAsync(userId, imported, tx, categoryMap);
            return;
        }

        if (existing is not null)
        {
            // Backfill: transações importadas antes da resolução de categorias podem estar sem
            // o categoryId de origem e/ou sem categoria — preenche sem sobrescrever o que existe.
            if (!string.IsNullOrEmpty(tx.CategoryId)
                && (string.IsNullOrEmpty(existing.OpenBankingCategoryId) || string.IsNullOrEmpty(existing.CategoryId)))
            {
                if (string.IsNullOrEmpty(existing.OpenBankingCategoryId))
                    existing.OpenBankingCategoryId = tx.CategoryId;
                if (string.IsNullOrEmpty(existing.CategoryId))
                    existing.CategoryId = await ResolveCategoryIdAsync(userId, tx.CategoryId, categoryMap);

                existing.UpdatedAt = DateTime.UtcNow;
                await _unitOfWork.Transactions.UpdateAsync(existing);
                await _unitOfWork.SaveChangesAsync();
            }

            return;
        }

        await _transactionService.CreateAsync(userId, new CreateTransactionRequestDto
        {
            AccountId = accountId,
            Amount = Math.Abs(tx.Amount),
            CategoryId = await ResolveCategoryIdAsync(userId, tx.CategoryId, categoryMap),
            Type = tx.Amount < 0 ? TransactionType.Expense : TransactionType.Income,
            Date = tx.Date,
            Description = tx.Description,
            Tags = [],
            Notes = null,
            ToAccountId = null,
            Status = TransactionStatus.Completed,
            ClientRequestId = $"bank-sync:{tx.Id}",
            Source = "bank_sync",
            ExternalId = tx.Id,
            OpenBankingCategoryId = tx.CategoryId
        });
    }

    private async Task UpsertCreditCardTransactionAsync(
        string userId, CreditCard card, BankMcpTransaction tx,
        IDictionary<string, string> categoryMap, List<CreditCardTransaction> reconciliationCandidates,
        CancellationToken ct)
    {
        var isPending = tx.Status == "PENDING";
        var existing = await _unitOfWork.CreditCardTransactions.GetByExternalIdAsync(userId, tx.Id);

        // Compra já cadastrada pela importação de fatura: adota a transação existente.
        // Compras pendentes mantêm o fluxo atual (a fatura importada é sempre fechada).
        if (existing is null && !isPending
            && FindInvoiceImportMatch(reconciliationCandidates, tx) is { } imported)
        {
            reconciliationCandidates.Remove(imported);
            await AdoptInvoiceImportTransactionAsync(userId, imported, tx, categoryMap);
            return;
        }
        if (existing is not null)
        {
            // Compra pendente confirmada pelo banco: valor, descrição e data podem ter mudado
            // entre a autorização e o lançamento definitivo.
            if (existing.IsPending && !isPending)
            {
                existing.IsPending = false;
                existing.Description = tx.Description;
                existing.PurchaseDate = tx.Date;
                existing.TotalAmount = Math.Abs(tx.Amount);
                existing.InstallmentAmount = Math.Abs(tx.Amount);
                existing.UpdatedAt = DateTime.UtcNow;
                await _unitOfWork.CreditCardTransactions.UpdateAsync(existing);
                await _unitOfWork.SaveChangesAsync();
                await _creditCardInvoiceService.RecalculateTotalAsync(userId, existing.InvoiceId);
            }

            // Backfill: mesmo tratamento das transações bancárias — só preenche o que está vazio.
            if (!string.IsNullOrEmpty(tx.CategoryId)
                && (string.IsNullOrEmpty(existing.OpenBankingCategoryId) || string.IsNullOrEmpty(existing.CategoryId)))
            {
                if (string.IsNullOrEmpty(existing.OpenBankingCategoryId))
                    existing.OpenBankingCategoryId = tx.CategoryId;
                if (string.IsNullOrEmpty(existing.CategoryId))
                    existing.CategoryId = await ResolveCategoryIdAsync(userId, tx.CategoryId, categoryMap);

                existing.UpdatedAt = DateTime.UtcNow;
                await _unitOfWork.CreditCardTransactions.UpdateAsync(existing);
                await _unitOfWork.SaveChangesAsync();
            }

            // A transação importada já está na fatura escolhida na importação (parcelas X/N em
            // faturas posteriores à compra); realinhar pela data da compra a moveria de fatura.
            if (existing.Source != CreditCardTransactionService.InvoiceImportSource)
                await RepairInvoiceLinkAsync(userId, card, existing);
            return;
        }

        await _creditCardTransactionService.CreateAsync(userId, new CreateCreditCardTransactionRequestDto
        {
            CreditCardId = card.Id,
            Description = tx.Description,
            CategoryId = await ResolveCategoryIdAsync(userId, tx.CategoryId, categoryMap),
            PurchaseDate = tx.Date,
            TotalAmount = Math.Abs(tx.Amount),
            TotalInstallments = 1,
            FirstInstallmentOnCurrentInvoice = true,
            IsRefund = false,
            ClientRequestId = null,
            Source = "bank_sync",
            ExternalId = tx.Id,
            IsPending = isPending,
            OpenBankingCategoryId = tx.CategoryId
        });
    }

    // Transações da importação de fatura (origem invoice_import) ainda sem ExternalId — as únicas
    // que o sync pode adotar. Lançamentos manuais, de comprovante e do próprio sync nunca entram.
    private async Task<List<CreditCardTransaction>> LoadInvoiceImportReconciliationCandidatesAsync(
        string userId, string creditCardId)
    {
        return (await _unitOfWork.CreditCardTransactions.GetByCardAsync(userId, creditCardId))
            .Where(t => t.Source == CreditCardTransactionService.InvoiceImportSource
                && string.IsNullOrEmpty(t.ExternalId)
                && !t.IsDeleted)
            .ToList();
    }

    // Correspondência da compra do banco com uma transação importada: mesmo valor (o da parcela,
    // que é o valor lançado na fatura) e data da compra com até 1 dia de diferença. Entre várias
    // candidatas, prefere a data mais próxima, depois a descrição igual e, por fim, a parcela mais
    // antiga — o desempate só troca qual transação recebe o ExternalId, sem perder lançamento.
    private static CreditCardTransaction? FindInvoiceImportMatch(
        IReadOnlyCollection<CreditCardTransaction> candidates, BankMcpTransaction tx)
    {
        if (candidates.Count == 0)
            return null;

        var amount = Math.Abs(tx.Amount);
        var description = InvoiceImportText.NormalizeDescription(tx.Description);

        return candidates
            .Where(t => string.IsNullOrEmpty(t.ExternalId)
                && Math.Abs(t.InstallmentAmount) == amount
                && Math.Abs((t.PurchaseDate.Date - tx.Date.Date).TotalDays) <= 1)
            .OrderBy(t => Math.Abs((t.PurchaseDate.Date - tx.Date.Date).TotalDays))
            .ThenBy(t => InvoiceImportText.NormalizeDescription(t.Description) == description ? 0 : 1)
            .ThenBy(t => t.InstallmentNumber)
            .ThenBy(t => t.CreatedAt)
            .FirstOrDefault();
    }

    // Vincula a transação importada à compra do banco: grava ExternalId e a categoria do Open
    // Finance; descrição, valor, fatura e categoria escolhidas na importação são mantidas
    // (a categoria só é preenchida se a importação a deixou vazia).
    private async Task AdoptInvoiceImportTransactionAsync(
        string userId, CreditCardTransaction imported, BankMcpTransaction tx,
        IDictionary<string, string> categoryMap)
    {
        imported.ExternalId = tx.Id;
        if (!string.IsNullOrEmpty(tx.CategoryId))
        {
            imported.OpenBankingCategoryId = tx.CategoryId;
            if (string.IsNullOrEmpty(imported.CategoryId))
                imported.CategoryId = await ResolveCategoryIdAsync(userId, tx.CategoryId, categoryMap);
        }

        imported.UpdatedAt = DateTime.UtcNow;
        await _unitOfWork.CreditCardTransactions.UpdateAsync(imported);
        await _unitOfWork.SaveChangesAsync();

        _logger.LogInformation(
            "Transação {TransactionId} da importação de fatura conciliada com a transação {ExternalId} do Open Finance",
            imported.Id, tx.Id);
    }

    // Transações da importação de extrato na conta, ainda sem ExternalId, a partir de 1 dia antes do início da
    // janela do sync (tolerância de data da conciliação). Carregadas uma vez por conta e por sync; manuais, de
    // recorrência e do próprio sync nunca entram (ver StatementImportReconciliation.IsCandidate).
    private async Task<List<Transaction>> LoadStatementImportReconciliationCandidatesAsync(
        string userId, string accountId, DateTime since)
    {
        var fromDate = since.Date.AddDays(-StatementImportReconciliation.DateToleranceDays);
        return (await _unitOfWork.Transactions.GetByAccountInPeriodAsync(userId, accountId, fromDate, null))
            .Where(t => StatementImportReconciliation.IsCandidate(t, accountId))
            .ToList();
    }

    // Vincula a transação importada ao lançamento do banco: grava ExternalId e a categoria do Open Finance;
    // descrição, valor, data e categoria escolhidas na importação são mantidas (a categoria só é preenchida se
    // a importação a deixou vazia). Atualiza só o documento: o saldo da conta não muda.
    private async Task AdoptStatementImportTransactionAsync(
        string userId, Transaction imported, BankMcpTransaction tx,
        IDictionary<string, string> categoryMap)
    {
        imported.ExternalId = tx.Id;
        if (!string.IsNullOrEmpty(tx.CategoryId))
        {
            imported.OpenBankingCategoryId = tx.CategoryId;
            if (string.IsNullOrEmpty(imported.CategoryId))
                imported.CategoryId = await ResolveCategoryIdAsync(userId, tx.CategoryId, categoryMap);
        }

        imported.UpdatedAt = DateTime.UtcNow;
        await _unitOfWork.Transactions.UpdateAsync(imported);
        await _unitOfWork.SaveChangesAsync();

        _logger.LogInformation(
            "Transação {TransactionId} da importação de extrato conciliada com a transação {ExternalId} do Open Finance",
            imported.Id, tx.Id);
    }

    // Remove do cartão o que veio do banco e não deveria estar nas faturas:
    // - compras pendentes que o banco deixou de retornar dentro da janela consultada
    //   (pré-autorização cancelada ou substituída por um lançamento com outro id). Só considera
    //   compras a partir do dia seguinte ao início da janela, para não depender do corte exato
    //   de datas/fuso da consulta ao Banco MCP;
    // - pagamentos de fatura importados antes de serem ignorados na importação.
    private async Task RemoveObsoleteCreditCardTransactionsAsync(
        string userId, string creditCardId, DateTime since, IReadOnlySet<string> fetchedExternalIds)
    {
        var windowStart = since.Date.AddDays(1);
        var stale = (await _unitOfWork.CreditCardTransactions.GetByCardAsync(userId, creditCardId))
            .Where(t => t.Source == "bank_sync"
                && (t.OpenBankingCategoryId == CreditCardPaymentCategoryId
                    || (t.IsPending
                        && t.PurchaseDate >= windowStart
                        && !string.IsNullOrEmpty(t.ExternalId)
                        && !fetchedExternalIds.Contains(t.ExternalId))))
            .ToList();

        if (stale.Count == 0)
            return;

        var invoiceIdsTouched = new HashSet<string>();
        foreach (var transaction in stale)
        {
            transaction.IsDeleted = true;
            transaction.UpdatedAt = DateTime.UtcNow;
            await _unitOfWork.CreditCardTransactions.UpdateAsync(transaction);
            invoiceIdsTouched.Add(transaction.InvoiceId);
        }

        await _unitOfWork.SaveChangesAsync();

        foreach (var invoiceId in invoiceIdsTouched)
            await _creditCardInvoiceService.RecalculateTotalAsync(userId, invoiceId);

        _logger.LogInformation(
            "{Count} transação(ões) obsoleta(s) do cartão {CreditCardId} removida(s) (pendentes que sumiram do banco ou pagamentos de fatura)",
            stale.Count, creditCardId);
    }

    // Realinha o InvoiceId de uma transação de cartão já importada quando ele não corresponde
    // mais ao período implicado pelo ClosingDay atual do cartão. Isso acontece quando o
    // ClosingDay era um valor provisório no momento em que a transação foi criada e foi
    // corrigido por uma sincronização posterior (ver comentário em SyncConnectionAsync) —
    // sem este reparo a transação ficaria presa a uma fatura diferente daquela que o usuário
    // vê como "Aberta", que passaria a exibir 0 transações.
    private async Task RepairInvoiceLinkAsync(string userId, CreditCard card, CreditCardTransaction existing)
    {
        var correctReferenceMonth = CreditCardDateUtils.ReferenceMonthForPurchaseDate(existing.PurchaseDate, card.ClosingDay);
        var currentInvoice = await _unitOfWork.CreditCardInvoices.GetByIdAsync(existing.InvoiceId);
        if (currentInvoice != null && currentInvoice.ReferenceMonth == correctReferenceMonth)
            return;

        var targetStatus = currentInvoice?.Status ?? InvoiceStatus.Open;
        var correctInvoice = await _creditCardInvoiceService.GetOrCreateInvoiceAsync(userId, card, correctReferenceMonth, targetStatus);
        if (correctInvoice.Id == existing.InvoiceId)
            return;

        var previousInvoiceId = existing.InvoiceId;
        existing.InvoiceId = correctInvoice.Id;
        existing.UpdatedAt = DateTime.UtcNow;
        await _unitOfWork.CreditCardTransactions.UpdateAsync(existing);
        await _unitOfWork.SaveChangesAsync();

        await _creditCardInvoiceService.RecalculateTotalAsync(userId, previousInvoiceId);
        await _creditCardInvoiceService.RecalculateTotalAsync(userId, correctInvoice.Id);
    }

    // Resolve a categoria do usuário pelo categoryId do Pluggy. Transações sem categoryId
    // no payload seguem o fluxo manual/Haiku existente (CategoryId = null).
    private async Task<string?> ResolveCategoryIdAsync(
        string userId, string? openBankingCategoryId, IDictionary<string, string> categoryMap)
    {
        if (string.IsNullOrEmpty(openBankingCategoryId))
            return null;

        if (categoryMap.TryGetValue(openBankingCategoryId, out var categoryId))
            return categoryId;

        // Não encontrado no mapa — o serviço resolve com fallback "Outros" (criando se necessário).
        categoryId = await _categoryMigrationService.ResolveUserCategoryIdAsync(userId, openBankingCategoryId);
        categoryMap[openBankingCategoryId] = categoryId;
        return categoryId;
    }

    private async Task ApplyCleanSlateAsync(string userId, CancellationToken ct)
    {
        var manualTransactions = await _unitOfWork.Transactions.GetManualByUserIdAsync(userId);
        foreach (var tx in manualTransactions)
        {
            tx.IsDeleted = true;
            await _unitOfWork.Transactions.UpdateAsync(tx);
        }

        _logger.LogInformation("CleanSlate: {Count} transações manuais arquivadas para usuário {UserId}",
            manualTransactions.Count(), userId);
    }

    private async Task<DateTime> CalculateCutoffDateAsync(string userId, CancellationToken ct)
    {
        var lastManual = await _unitOfWork.Transactions.GetLastManualDateAsync(userId);
        var twelveMonthsAgo = DateTime.UtcNow.AddMonths(-12);

        if (lastManual is null) return twelveMonthsAgo;

        var cutoff = lastManual.Value.AddDays(-15);
        return cutoff < twelveMonthsAgo ? twelveMonthsAgo : cutoff;
    }

    private static BankConnectionResponseDto MapToDto(BankConnection c) => new()
    {
        Id = c.Id,
        InstitutionName = c.InstitutionName,
        Status = c.Status.ToString(),
        ConnectedAt = c.ConnectedAt,
        LastSyncAt = c.LastSyncAt,
        SelectedAccounts = c.SelectedAccounts.Select(s => new SelectedBankAccountDto
        {
            ExternalAccountId = s.ExternalAccountId,
            BankName = s.BankName,
            Type = s.Type,
            Subtype = s.Subtype,
            Number = s.Number,
            MoneyManagerAccountId = s.MoneyManagerAccountId,
            MoneyManagerEntityType = s.MoneyManagerEntityType,
            LastSyncAt = s.LastSyncAt
        }).ToList()
    };
}
