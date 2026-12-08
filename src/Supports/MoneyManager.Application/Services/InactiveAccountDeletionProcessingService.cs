using Microsoft.Extensions.Logging;
using MoneyManager.Application.Services.Email;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Interfaces;
using MoneyManager.Observability;

namespace MoneyManager.Application.Services;

/// <summary>
/// Execução dos pedidos de exclusão de contas inativas pelo Worker (especificação 015). Para cada
/// pedido reservado: confere de novo a elegibilidade e cancela se a conta deixou de ser elegível;
/// enfileira o e-mail de conta excluída sem vínculo com o usuário (uma vez por ciclo de inatividade);
/// apaga a conta com <see cref="IAccountDeletionService.DeleteUserAccountAsAdminAsync"/>; e grava o
/// resultado e as contagens no pedido. Logs e passos do processo levam só IDs, códigos e contagens,
/// nunca e-mail, nome ou motivo.
/// </summary>
public interface IInactiveAccountDeletionProcessingService
{
    /// <summary>Indica se há trabalho (pedido pendente ou preso em execução).</summary>
    Task<bool> HasPendingWorkAsync(DateTime nowUtc, InactiveAccountDeletionProcessingSettings settings);

    Task<InactiveAccountDeletionProcessingSummary> ProcessPendingAsync(
        DateTime nowUtc,
        InactiveAccountDeletionProcessingSettings settings,
        CancellationToken cancellationToken);
}

/// <summary>Parâmetros do processamento dos pedidos.</summary>
public sealed record InactiveAccountDeletionProcessingSettings
{
    /// <summary>Pedido em execução há mais tempo que isto (Worker derrubado) volta para a fila.</summary>
    public TimeSpan StuckAfter { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>Execuções interrompidas aceitas antes de o pedido preso falhar.</summary>
    public int MaxAttempts { get; init; } = 3;

    /// <summary>Máximo de pedidos executados, um por vez, em cada ciclo do Worker.</summary>
    public int MaxRequestsPerCycle { get; init; } = 5;
}

/// <summary>Contagens de um ciclo de processamento.</summary>
/// <param name="Recovered">Pedidos presos devolvidos para a fila.</param>
/// <param name="FailedStuck">Pedidos presos que esgotaram as execuções e falharam.</param>
/// <param name="Completed">Contas excluídas.</param>
/// <param name="Cancelled">Pedidos cancelados porque a conta deixou de ser elegível.</param>
/// <param name="Failed">Pedidos que falharam neste ciclo.</param>
public sealed record InactiveAccountDeletionProcessingSummary(
    long Recovered,
    long FailedStuck,
    int Completed,
    int Cancelled,
    int Failed);

public class InactiveAccountDeletionProcessingService : IInactiveAccountDeletionProcessingService
{
    /// <summary>Página de cadastro do Web, aberta pelo botão do e-mail de conta excluída.</summary>
    public const string RegisterPath = "/register";

    /// <summary>Tipo de erro gravado no pedido preso que esgotou as execuções.</summary>
    public const string StuckErrorType = "ExecucaoInterrompida";

    private readonly IUnitOfWork _unitOfWork;
    private readonly IAccountDeletionService _accountDeletionService;
    private readonly IEmailOutboxService _emailOutboxService;
    private readonly EmailOptions _emailOptions;
    private readonly IProcessLogger _processLogger;
    private readonly ILogger<InactiveAccountDeletionProcessingService> _logger;

    public InactiveAccountDeletionProcessingService(
        IUnitOfWork unitOfWork,
        IAccountDeletionService accountDeletionService,
        IEmailOutboxService emailOutboxService,
        EmailOptions emailOptions,
        IProcessLogger processLogger,
        ILogger<InactiveAccountDeletionProcessingService> logger)
    {
        _unitOfWork = unitOfWork;
        _accountDeletionService = accountDeletionService;
        _emailOutboxService = emailOutboxService;
        _emailOptions = emailOptions;
        _processLogger = processLogger;
        _logger = logger;
    }

    public async Task<bool> HasPendingWorkAsync(DateTime nowUtc, InactiveAccountDeletionProcessingSettings settings)
    {
        if (await _unitOfWork.InactiveAccountDeletionRequests.AnyPendingAsync())
            return true;

        return await _unitOfWork.InactiveAccountDeletionRequests.AnyStuckAsync(nowUtc - settings.StuckAfter);
    }

    public async Task<InactiveAccountDeletionProcessingSummary> ProcessPendingAsync(
        DateTime nowUtc,
        InactiveAccountDeletionProcessingSettings settings,
        CancellationToken cancellationToken)
    {
        var released = await _unitOfWork.InactiveAccountDeletionRequests.ReleaseStuckAsync(
            nowUtc - settings.StuckAfter, settings.MaxAttempts, StuckErrorType, nowUtc);

        if (released.Requeued > 0 || released.Failed > 0)
        {
            _processLogger.AddWarning("Pedidos de exclusão presos em execução liberados", new Dictionary<string, object?>
            {
                ["requeued"] = released.Requeued,
                ["failed"] = released.Failed,
            });
        }

        int completed = 0, cancelled = 0, failed = 0;

        // Um pedido por vez: o próximo só é reservado depois de o anterior terminar
        for (var i = 0; i < settings.MaxRequestsPerCycle && !cancellationToken.IsCancellationRequested; i++)
        {
            var request = await _unitOfWork.InactiveAccountDeletionRequests.ClaimNextAsync(nowUtc);
            if (request is null)
                break;

            switch (await ProcessRequestAsync(request, nowUtc))
            {
                case InactiveAccountDeletionRequestStatus.Completed: completed++; break;
                case InactiveAccountDeletionRequestStatus.Cancelled: cancelled++; break;
                case InactiveAccountDeletionRequestStatus.Failed: failed++; break;
            }
        }

        var summary = new InactiveAccountDeletionProcessingSummary(
            released.Requeued, released.Failed, completed, cancelled, failed);
        _processLogger.AddStep("Pedidos de exclusão processados", new Dictionary<string, object?>
        {
            ["recovered"] = summary.Recovered,
            ["failedStuck"] = summary.FailedStuck,
            ["completed"] = summary.Completed,
            ["cancelled"] = summary.Cancelled,
            ["failed"] = summary.Failed,
        });

        return summary;
    }

    private async Task<InactiveAccountDeletionRequestStatus?> ProcessRequestAsync(
        InactiveAccountDeletionRequest request, DateTime nowUtc)
    {
        try
        {
            // A regra é conferida de novo: a pessoa pode ter voltado ou assinado o premium depois do pedido
            var check = await InactiveAccountDeletionCheck.LoadAsync(_unitOfWork, request.UserId, nowUtc);
            if (!check.Decision.IsEligible)
                return await CancelAsync(request, check.Decision.Eligibility, nowUtc);

            if (await ShouldQueueDeletedEmailAsync(request, check.Notice))
                await QueueDeletedEmailAsync(request, check.User!, nowUtc);

            AccountDeletionResult result;
            try
            {
                result = await _accountDeletionService.DeleteUserAccountAsAdminAsync(request.UserId);
            }
            catch (KeyNotFoundException)
            {
                // Apagado entre a verificação e a exclusão (ex.: pelo próprio usuário no perfil)
                return await CancelAsync(request, InactiveAccountDeletionEligibility.UserNotFound, nowUtc);
            }

            return await CompleteAsync(request, result, nowUtc);
        }
        catch (Exception ex)
        {
            return await FailAsync(request, ex, nowUtc);
        }
    }

    /// <summary>
    /// O e-mail sai uma vez por ciclo de inatividade: não sai se este pedido já o enfileirou (execução
    /// retomada) nem se outro pedido do usuário o enfileirou depois do aviso final do ciclo atual (novo
    /// pedido depois de uma falha).
    /// </summary>
    private async Task<bool> ShouldQueueDeletedEmailAsync(
        InactiveAccountDeletionRequest request, UserInactivityNotice? notice)
    {
        if (request.DeletedEmailQueuedAt.HasValue)
            return false;

        var cycleStart = notice?.FinalNoticeSentAt ?? DateTime.MinValue;
        var userRequests = await _unitOfWork.InactiveAccountDeletionRequests.GetByUserIdAsync(request.UserId);

        return !userRequests.Any(r =>
            r.Id != request.Id && r.DeletedEmailQueuedAt is { } queuedAt && queuedAt >= cycleStart);
    }

    /// <summary>
    /// Enfileira o e-mail de conta excluída sem <c>userId</c>, para que ele não seja apagado com a conta;
    /// a fila apaga o endereço depois do envio. Uma falha aqui faz o pedido falhar antes de apagar.
    /// </summary>
    private async Task QueueDeletedEmailAsync(InactiveAccountDeletionRequest request, User user, DateTime nowUtc)
    {
        await _emailOutboxService.EnqueueAsync(
            EmailType.InactiveAccountDeleted,
            userId: null,
            user.Email,
            new Dictionary<string, string>
            {
                [EmailTemplateCatalog.Name] = user.Name,
                [EmailTemplateCatalog.Link] = BuildRegisterLink(),
            });

        await _unitOfWork.InactiveAccountDeletionRequests.MarkDeletedEmailQueuedAsync(request.Id, nowUtc);
        _processLogger.AddStep("E-mail de conta excluída enfileirado", new Dictionary<string, object?>
        {
            ["requestId"] = request.Id,
            ["userId"] = request.UserId,
        });
    }

    private string BuildRegisterLink() => $"{_emailOptions.WebBaseUrl.TrimEnd('/')}{RegisterPath}";

    private async Task<InactiveAccountDeletionRequestStatus> CancelAsync(
        InactiveAccountDeletionRequest request, InactiveAccountDeletionEligibility reason, DateTime nowUtc)
    {
        await _unitOfWork.InactiveAccountDeletionRequests.CancelAsync(request.Id, reason.ToString(), nowUtc);

        _logger.LogInformation(
            "Exclusão de conta inativa cancelada: {CancelReason}. RequestId: {RequestId}, UserId: {UserId}",
            reason, request.Id, request.UserId);
        _processLogger.AddStep("Pedido de exclusão cancelado", new Dictionary<string, object?>
        {
            ["requestId"] = request.Id,
            ["userId"] = request.UserId,
            ["cancelReason"] = reason.ToString(),
        });

        return InactiveAccountDeletionRequestStatus.Cancelled;
    }

    private async Task<InactiveAccountDeletionRequestStatus> CompleteAsync(
        InactiveAccountDeletionRequest request, AccountDeletionResult result, DateTime nowUtc)
    {
        var counts = result.DeletedCounts.ToDictionary(c => c.CollectionName, c => c.Count);
        await _unitOfWork.InactiveAccountDeletionRequests.CompleteAsync(request.Id, counts, result.TotalDeleted, nowUtc);

        _logger.LogInformation(
            "Exclusão de conta inativa concluída: {TotalDeleted} documentos apagados. RequestId: {RequestId}, UserId: {UserId}",
            result.TotalDeleted, request.Id, request.UserId);
        _processLogger.AddStep("Conta inativa excluída", new Dictionary<string, object?>
        {
            ["requestId"] = request.Id,
            ["userId"] = request.UserId,
            ["requestedBy"] = request.RequestedBy,
            ["totalDeleted"] = result.TotalDeleted,
            ["deletedCounts"] = counts,
        });

        return InactiveAccountDeletionRequestStatus.Completed;
    }

    private async Task<InactiveAccountDeletionRequestStatus?> FailAsync(
        InactiveAccountDeletionRequest request, Exception exception, DateTime nowUtc)
    {
        // Só o tipo do erro: a mensagem pode trazer dados da resposta de outro serviço
        var errorType = exception.GetType().Name;
        _logger.LogWarning(
            "Exclusão de conta inativa falhou ({ErrorType}). RequestId: {RequestId}, UserId: {UserId}",
            errorType, request.Id, request.UserId);
        _processLogger.AddWarning("Pedido de exclusão com falha", new Dictionary<string, object?>
        {
            ["requestId"] = request.Id,
            ["userId"] = request.UserId,
            ["errorType"] = errorType,
        });

        try
        {
            await _unitOfWork.InactiveAccountDeletionRequests.FailAsync(request.Id, errorType, nowUtc);
            return InactiveAccountDeletionRequestStatus.Failed;
        }
        catch (Exception ex)
        {
            // Sem conseguir gravar a falha, o pedido fica em execução e volta como preso depois do prazo
            _logger.LogError(
                "Falha ao registrar o erro do pedido de exclusão ({ErrorType}). RequestId: {RequestId}",
                ex.GetType().Name, request.Id);
            return null;
        }
    }
}
