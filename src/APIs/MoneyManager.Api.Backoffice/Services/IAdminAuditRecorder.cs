namespace MoneyManager.Api.Administration.Services;

/// <summary>
/// Gravação de um registro de auditoria de ação administrativa (<c>admin_audit_actions</c>).
/// Implementada pelo <see cref="AdminAuditService"/>; existe para os controllers poderem ser testados
/// sem MongoDB.
/// </summary>
public interface IAdminAuditRecorder
{
    Task RecordAsync(
        string action,
        string operatorUsername,
        string targetUserId,
        object? parameters,
        bool isSuccess,
        object? result,
        string? errorMessage = null);
}
