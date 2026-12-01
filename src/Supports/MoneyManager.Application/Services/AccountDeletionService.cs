using MoneyManager.Domain.Interfaces;
using Microsoft.Extensions.Logging;

namespace MoneyManager.Application.Services;

public interface IAccountDeletionService
{
    Task<bool> DeleteUserAccountAsync(string userId, string password);
    Task<int> GetUserDataCountAsync(string userId);
}

public class AccountDeletionService : IAccountDeletionService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ILogger<AccountDeletionService> _logger;

    public AccountDeletionService(IUnitOfWork unitOfWork, ILogger<AccountDeletionService> logger)
    {
        _unitOfWork = unitOfWork;
        _logger = logger;
    }

    public async Task<int> GetUserDataCountAsync(string userId)
    {
        var accounts = await _unitOfWork.Accounts.GetByUserIdAsync(userId);
        var categories = await _unitOfWork.Categories.GetByUserIdAsync(userId);
        var transactions = await _unitOfWork.Transactions.GetByUserIdAsync(userId);
        var budgets = await _unitOfWork.Budgets.GetByUserIdAsync(userId);
        var recurring = await _unitOfWork.RecurringTransactions.GetByUserIdAsync(userId);

        return accounts.Count() + categories.Count() + transactions.Count() + budgets.Count() + recurring.Count();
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
            await LogExternalSubscriptionAsync(userId);

            // Exclui os dados do usuário em todas as coleções da lista única, na ordem definida,
            // com queries filtradas por userId (sem carregar documentos em memória). Se uma etapa
            // falhar, o usuário não é apagado e a exclusão pode ser repetida até concluir.
            foreach (var collection in UserDataCollections.All)
            {
                await collection.DeleteByUserIdAsync(_unitOfWork, userId);
            }

            // O usuário é apagado por último, depois de todos os seus dados
            await _unitOfWork.Users.DeleteAsync(userId);
            await _unitOfWork.SaveChangesAsync();

            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Erro ao deletar conta do usuário {UserId}", userId);
            throw new Exception("Erro ao deletar conta. Por favor, tente novamente.", ex);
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

