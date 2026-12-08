using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Interfaces;
using Microsoft.Extensions.Logging;

namespace MoneyManager.Application.Services;

public interface IAccountDeletionService
{
    Task<bool> DeleteUserAccountAsync(string userId, string password);
    Task<int> GetUserDataCountAsync(string userId);

    /// <summary>
    /// Exclusão administrativa: apaga a conta inteira sem pedir a senha do usuário, pelo mesmo
    /// núcleo da exclusão pelo perfil, e devolve a quantidade apagada por coleção. Quem chama é
    /// responsável por conferir antes se a conta pode ser excluída.
    /// </summary>
    Task<AccountDeletionResult> DeleteUserAccountAsAdminAsync(string userId);
}

/// <summary>
/// Resultado de uma exclusão de conta: quantidade de documentos apagados em cada coleção de
/// <see cref="UserDataCollections.All"/>, na ordem de exclusão. O próprio usuário não entra na
/// contagem.
/// </summary>
public sealed record AccountDeletionResult(IReadOnlyList<UserDataCollectionCount> DeletedCounts)
{
    public long TotalDeleted => DeletedCounts.Sum(c => c.Count);
}

public class AccountDeletionService : IAccountDeletionService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly IBankMcpClient _bankMcpClient;
    private readonly IEncryptionService _encryptionService;
    private readonly ILogger<AccountDeletionService> _logger;

    public AccountDeletionService(
        IUnitOfWork unitOfWork,
        IBankMcpClient bankMcpClient,
        IEncryptionService encryptionService,
        ILogger<AccountDeletionService> logger)
    {
        _unitOfWork = unitOfWork;
        _bankMcpClient = bankMcpClient;
        _encryptionService = encryptionService;
        _logger = logger;
    }

    public async Task<int> GetUserDataCountAsync(string userId)
    {
        // Soma, contando no banco, os documentos do usuário em todas as coleções que a exclusão apaga
        var counts = await UserDataCollections.CountPerCollectionAsync(_unitOfWork, userId);
        var total = counts.Sum(c => c.Count);

        return (int)Math.Min(total, int.MaxValue);
    }

    public async Task<bool> DeleteUserAccountAsync(string userId, string password)
    {
        var user = await _unitOfWork.Users.GetByIdAsync(userId);
        if (user == null)
        {
            throw new KeyNotFoundException("Usuário não encontrado");
        }

        if (!BCrypt.Net.BCrypt.Verify(password, user.PasswordHash))
        {
            throw new UnauthorizedAccessException("Senha incorreta");
        }

        try
        {
            await DeleteAccountCoreAsync(userId, user);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Erro ao deletar conta do usuário {UserId}", userId);
            throw new Exception("Erro ao deletar conta. Por favor, tente novamente.", ex);
        }
    }

    public async Task<AccountDeletionResult> DeleteUserAccountAsAdminAsync(string userId)
    {
        var user = await _unitOfWork.Users.GetByIdAsync(userId);
        if (user == null)
        {
            throw new KeyNotFoundException("Usuário não encontrado");
        }

        try
        {
            return await DeleteAccountCoreAsync(userId, user);
        }
        catch (Exception ex)
        {
            // A exceção original segue para quem chamou, que registra só o tipo do erro no pedido
            _logger.LogError(ex, "Exclusão administrativa: erro ao excluir a conta. UserId: {UserId}", userId);
            throw;
        }
    }

    /// <summary>
    /// Núcleo comum das exclusões pelo perfil e administrativa: revoga o consentimento bancário,
    /// registra a assinatura externa, apaga as coleções da lista única, na ordem definida, e o
    /// usuário por último.
    /// </summary>
    private async Task<AccountDeletionResult> DeleteAccountCoreAsync(string userId, User user)
    {
        // Antes de apagar as conexões bancárias, tenta revogar o consentimento no Banco MCP
        await RevokeBankConsentsAsync(userId, user);
        await LogExternalSubscriptionAsync(userId);

        // Exclui os dados do usuário em todas as coleções da lista única, na ordem definida,
        // com queries filtradas por userId (sem carregar documentos em memória). Cada coleção é
        // contada no banco logo antes de ser apagada. Se uma etapa falhar, o usuário não é
        // apagado e a exclusão pode ser repetida até concluir.
        var deletedCounts = new List<UserDataCollectionCount>(UserDataCollections.All.Count);
        foreach (var collection in UserDataCollections.All)
        {
            var count = await collection.CountByUserIdAsync(_unitOfWork, userId);
            await collection.DeleteByUserIdAsync(_unitOfWork, userId);
            deletedCounts.Add(new UserDataCollectionCount(collection.CollectionName, count));
        }

        // O usuário é apagado por último, depois de todos os seus dados
        await _unitOfWork.Users.DeleteAsync(userId);
        await _unitOfWork.SaveChangesAsync();

        return new AccountDeletionResult(deletedCounts);
    }

    /// <summary>
    /// Tenta revogar no Banco MCP o consentimento de cada conexão bancária ativa do usuário.
    /// Falhas (usuário sem chave, chave inválida ou expirada, serviço fora do ar) não
    /// interrompem a exclusão: ficam em log só com o ID do usuário, o ID da conexão e o tipo
    /// do erro, e os dados locais são apagados em seguida.
    /// </summary>
    private async Task RevokeBankConsentsAsync(string userId, User user)
    {
        // O repositório já ignora conexões desconectadas (IsDeleted), cujo consentimento foi
        // revogado na própria desconexão
        var connections = (await _unitOfWork.BankConnections.GetByUserIdAsync(userId))
            .Where(c => !c.IsDeleted && !string.IsNullOrWhiteSpace(c.ExternalConnectionId))
            .ToList();
        if (connections.Count == 0)
        {
            return;
        }

        if (string.IsNullOrEmpty(user.BankMcpApiKey))
        {
            _logger.LogWarning(
                "Exclusão de conta: {ConnectionCount} conexão(ões) bancária(s) sem chave do Banco MCP; consentimento não revogado. UserId: {UserId}",
                connections.Count,
                userId);
            return;
        }

        string apiKey;
        try
        {
            apiKey = _encryptionService.Decrypt(user.BankMcpApiKey);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                "Exclusão de conta: chave do Banco MCP não pôde ser lida ({ErrorType}); consentimento não revogado. UserId: {UserId}",
                ex.GetType().Name,
                userId);
            return;
        }

        foreach (var connection in connections)
        {
            try
            {
                await _bankMcpClient.DisconnectAsync(apiKey, connection.ExternalConnectionId, CancellationToken.None);
                _logger.LogInformation(
                    "Exclusão de conta: consentimento revogado no Banco MCP. UserId: {UserId}, ConnectionId: {ConnectionId}",
                    userId,
                    connection.Id);
            }
            catch (Exception ex)
            {
                // A exceção não vai para o log para não arriscar expor a chave ou dados da resposta
                _logger.LogWarning(
                    "Exclusão de conta: falha ao revogar consentimento no Banco MCP ({ErrorType}). UserId: {UserId}, ConnectionId: {ConnectionId}",
                    ex.GetType().Name,
                    userId,
                    connection.Id);
            }
        }
    }

    /// <summary>
    /// A exclusão apaga o registro da assinatura, mas não cancela a cobrança no provedor de
    /// pagamento. Quando a assinatura tem identificador externo, registra isso em log (só com
    /// o ID do usuário) para conferência manual.
    /// </summary>
    private async Task LogExternalSubscriptionAsync(string userId)
    {
        var subscription = await _unitOfWork.Subscriptions.GetByUserIdAsync(userId);
        if (!string.IsNullOrWhiteSpace(subscription?.ExternalSubscriptionId))
        {
            _logger.LogWarning(
                "Exclusão de conta: assinatura com identificador externo apagada sem cancelar a cobrança no provedor. UserId: {UserId}",
                userId);
        }
    }
}

