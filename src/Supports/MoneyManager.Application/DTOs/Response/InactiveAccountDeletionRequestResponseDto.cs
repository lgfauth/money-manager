namespace MoneyManager.Application.DTOs.Response;

/// <summary>Pedido de exclusão criado, ou o pedido ativo já existente para o usuário.</summary>
public class InactiveAccountDeletionRequestResponseDto
{
    public string RequestId { get; set; } = string.Empty;
    public string UserId { get; set; } = string.Empty;

    /// <summary><c>Pending</c> ou <c>Processing</c>.</summary>
    public string Status { get; set; } = string.Empty;

    public DateTime RequestedAt { get; set; }

    /// <summary>Verdadeiro quando já havia um pedido ativo e nenhum novo foi criado.</summary>
    public bool AlreadyQueued { get; set; }
}
