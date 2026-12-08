using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.DTOs.Response;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Exceptions;
using MoneyManager.Domain.Interfaces;

namespace MoneyManager.Application.Services;

public interface IInactiveAccountDeletionAdminService
{
    /// <summary>
    /// Situação da conta para a exclusão por inatividade, volume de dados por coleção e conexões
    /// bancárias ativas, calculados na hora. Nulo quando o usuário não existe ou está excluído.
    /// </summary>
    Task<InactiveAccountDeletionInfoResponseDto?> GetDeletionInfoAsync(string userId);

    /// <summary>
    /// Registra o pedido de exclusão para o Worker executar. Confere a regra e o e-mail digitado (sem
    /// diferenciar maiúsculas nem espaços nas pontas) e devolve o pedido criado ou, se já houver um
    /// ativo, esse pedido com <c>AlreadyQueued</c>. Usuário inexistente ou excluído →
    /// <see cref="KeyNotFoundException"/>; conta não elegível ou e-mail diferente →
    /// <see cref="InactiveAccountDeletionRejectedException"/>. O pedido valida a entrada antes
    /// (<c>InactiveAccountDeletionRequestValidator</c>, no controller).
    /// </summary>
    Task<InactiveAccountDeletionRequestResponseDto> RequestDeletionAsync(
        string userId, InactiveAccountDeletionRequestDto request, string requestedBy);
}

/// <summary>
/// Exclusão de contas inativas pelo admin no Backoffice (especificação 015). Monta os dados da
/// <see cref="InactiveAccountDeletionPolicy"/> com <see cref="InactiveAccountDeletionCheck"/> e conta os documentos
/// com <see cref="UserDataCollections.CountPerCollectionAsync"/>, sem carregá-los. Não depende do
/// Banco MCP nem da chave de criptografia, que a API Backoffice não tem.
/// </summary>
public class InactiveAccountDeletionAdminService : IInactiveAccountDeletionAdminService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly TimeProvider _timeProvider;

    public InactiveAccountDeletionAdminService(IUnitOfWork unitOfWork, TimeProvider timeProvider)
    {
        _unitOfWork = unitOfWork;
        _timeProvider = timeProvider;
    }

    public async Task<InactiveAccountDeletionInfoResponseDto?> GetDeletionInfoAsync(string userId)
    {
        var check = await InactiveAccountDeletionCheck.LoadAsync(
            _unitOfWork, userId, _timeProvider.GetUtcNow().UtcDateTime);
        var decision = check.Decision;
        if (decision.Eligibility == InactiveAccountDeletionEligibility.UserNotFound)
            return null;

        var counts = await UserDataCollections.CountPerCollectionAsync(_unitOfWork, userId);
        // O repositório já ignora conexões desconectadas (IsDeleted)
        var activeConnections = (await _unitOfWork.BankConnections.GetByUserIdAsync(userId))
            .Count(c => !c.IsDeleted);

        return new InactiveAccountDeletionInfoResponseDto
        {
            UserId = userId,
            Eligibility = decision.Eligibility.ToString(),
            DeletionEligibleAt = decision.DeletionEligibleAt,
            Collections = counts
                .Select(c => new UserDataCollectionCountResponseDto { CollectionName = c.CollectionName, Count = c.Count })
                .ToList(),
            TotalDocuments = counts.Sum(c => c.Count),
            ActiveBankConnectionCount = activeConnections,
            HasActiveBankConnection = activeConnections > 0,
        };
    }

    public async Task<InactiveAccountDeletionRequestResponseDto> RequestDeletionAsync(
        string userId, InactiveAccountDeletionRequestDto request, string requestedBy)
    {
        ArgumentNullException.ThrowIfNull(request);

        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
        var check = await InactiveAccountDeletionCheck.LoadAsync(_unitOfWork, userId, nowUtc);
        var decision = check.Decision;

        if (decision.Eligibility == InactiveAccountDeletionEligibility.UserNotFound)
            throw new KeyNotFoundException("Usuário não encontrado");

        if (!decision.IsEligible)
        {
            throw new InactiveAccountDeletionRejectedException(
                decision.Eligibility.ToString(), DescribeRefusal(decision), decision.DeletionEligibleAt);
        }

        if (!EmailMatches(check.User!.Email, request.ConfirmEmail))
        {
            throw new InactiveAccountDeletionRejectedException(
                InactiveAccountDeletionRejectedException.EmailMismatchCode,
                "O e-mail digitado não confere com o e-mail do usuário.");
        }

        var deletionRequest = new InactiveAccountDeletionRequest
        {
            UserId = userId,
            RequestedBy = requestedBy,
            Reason = request.Reason.Trim(),
            RequestedAt = nowUtc,
            UpdatedAt = nowUtc,
        };

        // Duas tentativas: o pedido ativo encontrado na primeira pode terminar antes de ser lido
        for (var attempt = 0; attempt < 2; attempt++)
        {
            if (await _unitOfWork.InactiveAccountDeletionRequests.TryCreateAsync(deletionRequest))
                return MapRequest(deletionRequest, alreadyQueued: false);

            var active = await _unitOfWork.InactiveAccountDeletionRequests.GetActiveByUserIdAsync(userId);
            if (active is not null)
                return MapRequest(active, alreadyQueued: true);
        }

        throw new InvalidOperationException("Não foi possível registrar o pedido de exclusão. Tente novamente.");
    }

    /// <summary>Mensagem da recusa pela regra, em português, para o admin.</summary>
    public static string DescribeRefusal(InactiveAccountDeletionDecision decision) => decision.Eligibility switch
    {
        InactiveAccountDeletionEligibility.PremiumActive => "A conta tem plano premium em vigor.",
        InactiveAccountDeletionEligibility.ReturnedAfterNotice => "O usuário voltou a acessar depois do aviso de ausência.",
        InactiveAccountDeletionEligibility.FinalNoticeNotSent => "O aviso final de ausência não foi enviado no ciclo atual.",
        InactiveAccountDeletionEligibility.GracePeriodNotOver when decision.DeletionEligibleAt is { } eligibleAt =>
            $"O prazo para a exclusão termina em {InactivityNoticeService.FormatDeletionDate(eligibleAt)}.",
        InactiveAccountDeletionEligibility.GracePeriodNotOver => "O prazo para a exclusão ainda não terminou.",
        InactiveAccountDeletionEligibility.UserNotFound => "Usuário não encontrado.",
        _ => "A conta não pode ser excluída por inatividade.",
    };

    // Sem diferenciar maiúsculas nem espaços nas pontas
    private static bool EmailMatches(string userEmail, string? typedEmail)
        => !string.IsNullOrWhiteSpace(typedEmail)
            && string.Equals(userEmail?.Trim(), typedEmail.Trim(), StringComparison.OrdinalIgnoreCase);

    private static InactiveAccountDeletionRequestResponseDto MapRequest(InactiveAccountDeletionRequest request, bool alreadyQueued)
        => new()
        {
            RequestId = request.Id,
            UserId = request.UserId,
            Status = request.Status.ToString(),
            RequestedAt = request.RequestedAt,
            AlreadyQueued = alreadyQueued,
        };
}
