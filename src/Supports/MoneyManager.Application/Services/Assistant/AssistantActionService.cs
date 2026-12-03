using Microsoft.Extensions.Logging;
using MongoDB.Bson;
using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.DTOs.Response;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Exceptions;
using MoneyManager.Domain.Interfaces;

namespace MoneyManager.Application.Services.Assistant;

public interface IAssistantActionService
{
    /// <summary>
    /// Grava a alteração proposta pelo assistente, sem mudar valores (conta: edição manual com os mesmos dados; cartão: só a categoria). Idempotente:
    /// confirmar de novo devolve o resultado já aplicado sem gravar outra vez. Proposta inexistente
    /// ou de outro usuário: <see cref="KeyNotFoundException"/>. Expirada, cancelada, transação ou
    /// categoria que mudou depois da proposta, ou que deixou de poder ser editada:
    /// <see cref="AssistantActionConflictException"/>, sem gravar nada.
    /// <para>
    /// Num lote (<see cref="AssistantPendingActionType.RecategorizeBatch"/>), aplica só as transações
    /// de <paramref name="transactionIds"/> (todas, quando nulo) e marca as demais como não
    /// selecionadas. Cada item é conferido e gravado à parte: conflito ou erro num item o marca como
    /// falho e não impede os outros, e o lote não volta a pendente. Id fora do lote:
    /// <see cref="InvalidOperationException"/>. Na proposta individual, <paramref name="transactionIds"/>
    /// é ignorado.
    /// </para>
    /// </summary>
    Task<AssistantPendingActionResponseDto> ConfirmAsync(string userId, string actionId, IReadOnlyCollection<string>? transactionIds = null);

    /// <summary>
    /// Cancela a proposta pendente. Idempotente para proposta já cancelada; proposta vencida volta
    /// como expirada. Já confirmada: <see cref="AssistantActionConflictException"/>. Inexistente ou de
    /// outro usuário: <see cref="KeyNotFoundException"/>.
    /// </summary>
    Task<AssistantPendingActionResponseDto> CancelAsync(string userId, string actionId);
}

/// <summary>
/// Confirmação e cancelamento das alterações propostas pelo assistente (especificação 009). Executa
/// fora do loop do modelo: só o clique do usuário grava. A troca de situação é atômica no banco, então
/// duas confirmações simultâneas gravam uma vez só.
/// </summary>
public class AssistantActionService : IAssistantActionService
{
    /// <summary>Prazo para o usuário confirmar uma proposta.</summary>
    public static readonly TimeSpan ActionLifetime = TimeSpan.FromMinutes(10);

    /// <summary>Tamanho máximo da descrição copiada para o cartão de confirmação.</summary>
    public const int MaxDescriptionLength = 120;

    public const string ActionNotFoundMessage = "Proposta não encontrada.";
    public const string ExpiredMessage = "Esta proposta expirou. Peça de novo ao assistente se ainda quiser a mudança.";
    public const string CancelledMessage = "Esta proposta foi cancelada e não foi aplicada.";
    public const string AlreadyConfirmedMessage = "Esta proposta já foi confirmada e aplicada.";
    public const string CategoryChangedMessage =
        "A categoria da transação mudou depois da proposta, por isso nada foi alterado. Peça de novo ao assistente se ainda quiser a mudança.";

    public const string ItemNotInBatchMessage = "Uma das transações selecionadas não faz parte desta proposta.";
    public const string ItemCategoryChangedMessage = "A categoria da transação mudou depois da proposta.";
    public const string ItemFailedMessage = "Não foi possível alterar esta transação agora. Tente de novo pela lista de transações.";

    private readonly IUnitOfWork _unitOfWork;
    private readonly ISubscriptionService _subscriptionService;
    private readonly ITransactionService _transactionService;
    private readonly ICreditCardTransactionService _creditCardTransactionService;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<AssistantActionService> _logger;

    public AssistantActionService(
        IUnitOfWork unitOfWork,
        ISubscriptionService subscriptionService,
        ITransactionService transactionService,
        ICreditCardTransactionService creditCardTransactionService,
        TimeProvider timeProvider,
        ILogger<AssistantActionService> logger)
    {
        _unitOfWork = unitOfWork;
        _subscriptionService = subscriptionService;
        _transactionService = transactionService;
        _creditCardTransactionService = creditCardTransactionService;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<AssistantPendingActionResponseDto> ConfirmAsync(
        string userId,
        string actionId,
        IReadOnlyCollection<string>? transactionIds = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        await _subscriptionService.EnsurePremiumAccessAsync(userId);

        var action = await LoadActionAsync(userId, actionId);
        var now = Now();
        EnsureCanConfirm(action, now);
        if (action.Status == AssistantPendingActionStatus.Confirmed)
            return Map(action, now);

        if (action.Type == AssistantPendingActionType.RecategorizeBatch)
            return await ConfirmBatchAsync(userId, actionId, action, transactionIds, now);

        // Confere de novo o que a ferramenta conferiu: a transação e a categoria podem ter mudado
        var payload = action.Payload;
        var target = await AssistantRecategorization.LoadTargetAsync(_unitOfWork, userId, payload.TransactionId)
                     ?? throw new AssistantActionConflictException(
                         $"{AssistantRecategorization.TransactionNotFoundMessage} Nada foi alterado.");

        if (!string.Equals(target.CategoryId ?? string.Empty, payload.FromCategoryId ?? string.Empty, StringComparison.Ordinal))
            throw new AssistantActionConflictException(CategoryChangedMessage);

        var category = await AssistantRecategorization.LoadCategoryAsync(_unitOfWork, userId, payload.ToCategoryId)
                       ?? throw new AssistantActionConflictException(
                           $"A categoria \"{payload.ToCategoryName}\" não existe mais. Nada foi alterado.");

        var refusal = AssistantRecategorization.CheckCategory(target, category)
                      ?? await AssistantRecategorization.CheckEditableAsync(_unitOfWork, userId, target);
        if (refusal is not null)
            throw new AssistantActionConflictException($"{refusal} Nada foi alterado.");

        // Reserva a proposta antes de gravar: só uma confirmação passa daqui
        if (!await _unitOfWork.AssistantPendingActions.TryChangeStatusAsync(
                action.Id, userId, AssistantPendingActionStatus.Pending, AssistantPendingActionStatus.Confirmed, now, now, now))
        {
            // Outra requisição confirmou, cancelou ou o prazo venceu entre a leitura e a reserva
            var current = await LoadActionAsync(userId, actionId);
            EnsureCanConfirm(current, Now());
            return Map(current, Now());
        }

        try
        {
            await ApplyAsync(userId, target, category.Id);
        }
        catch
        {
            // A gravação falhou: a proposta volta a pendente para o usuário poder tentar de novo
            await _unitOfWork.AssistantPendingActions.TryChangeStatusAsync(
                action.Id, userId, AssistantPendingActionStatus.Confirmed, AssistantPendingActionStatus.Pending, null, Now(), null);
            throw;
        }

        action.Status = AssistantPendingActionStatus.Confirmed;
        action.ResolvedAt = now;
        action.UpdatedAt = now;

        _logger.LogInformation(
            "Proposta do assistente confirmada: {ActionId}, mensagem {MessageId}, tipo {ActionType}, origem {Source}",
            action.Id, action.MessageId, action.Type, payload.Source);

        return Map(action, now);
    }

    /// <summary>
    /// Confirmação do lote: reserva a proposta de forma atômica, como a individual, e depois confere
    /// e grava item a item, guardando a situação de cada um logo em seguida.
    /// </summary>
    private async Task<AssistantPendingActionResponseDto> ConfirmBatchAsync(
        string userId,
        string actionId,
        AssistantPendingAction action,
        IReadOnlyCollection<string>? transactionIds,
        DateTime now)
    {
        var batchIds = action.Items.Select(item => item.Payload.TransactionId).ToHashSet(StringComparer.Ordinal);
        var selected = transactionIds is null ? batchIds : transactionIds.ToHashSet(StringComparer.Ordinal);
        if (selected.Count == 0 || !selected.IsSubsetOf(batchIds))
            throw new InvalidOperationException(ItemNotInBatchMessage);

        // Reserva antes de gravar: só uma confirmação passa daqui
        if (!await _unitOfWork.AssistantPendingActions.TryChangeStatusAsync(
                action.Id, userId, AssistantPendingActionStatus.Pending, AssistantPendingActionStatus.Confirmed, now, now, now))
        {
            // Outra requisição confirmou, cancelou ou o prazo venceu entre a leitura e a reserva
            var current = await LoadActionAsync(userId, actionId);
            EnsureCanConfirm(current, Now());
            return Map(current, Now());
        }

        foreach (var item in action.Items.Where(item => !selected.Contains(item.Payload.TransactionId)))
            item.Status = AssistantRecategorizationItemStatus.NotSelected;

        // Sem volta a pendente: parte dos itens pode já ter sido gravada. Cada item fica com o seu resultado.
        foreach (var item in action.Items.Where(item => selected.Contains(item.Payload.TransactionId)))
        {
            try
            {
                var failure = await TryApplyItemAsync(userId, item.Payload);
                item.Status = failure is null ? AssistantRecategorizationItemStatus.Applied : AssistantRecategorizationItemStatus.Failed;
                item.FailureMessage = failure;
            }
            catch (Exception exception)
            {
                _logger.LogError(
                    exception,
                    "Falha ao aplicar item do lote do assistente: proposta {ActionId}, transação {TransactionId}, origem {Source}",
                    action.Id, item.Payload.TransactionId, item.Payload.Source);
                item.Status = AssistantRecategorizationItemStatus.Failed;
                item.FailureMessage = ItemFailedMessage;
            }

            await _unitOfWork.AssistantPendingActions.UpdateItemsAsync(action.Id, userId, action.Items, Now());
        }

        action.Status = AssistantPendingActionStatus.Confirmed;
        action.ResolvedAt = now;
        action.UpdatedAt = Now();

        _logger.LogInformation(
            "Lote do assistente confirmado: {ActionId}, mensagem {MessageId}, {Selected} selecionadas de {Total}, " +
            "{Applied} aplicadas, {Failed} com falha",
            action.Id, action.MessageId, selected.Count, action.Items.Count,
            action.Items.Count(item => item.Status == AssistantRecategorizationItemStatus.Applied),
            action.Items.Count(item => item.Status == AssistantRecategorizationItemStatus.Failed));

        return Map(action, now);
    }

    /// <summary>
    /// Confere de novo um item do lote, pelas regras da proposta, e grava. Devolve o motivo quando o
    /// item não pode ser aplicado; nulo quando foi gravado.
    /// </summary>
    private async Task<string?> TryApplyItemAsync(string userId, AssistantRecategorizationPayload payload)
    {
        var target = await AssistantRecategorization.LoadTargetAsync(_unitOfWork, userId, payload.TransactionId);
        if (target is null)
            return AssistantRecategorization.TransactionNotFoundMessage;

        if (!string.Equals(target.CategoryId ?? string.Empty, payload.FromCategoryId ?? string.Empty, StringComparison.Ordinal))
            return ItemCategoryChangedMessage;

        var category = await AssistantRecategorization.LoadCategoryAsync(_unitOfWork, userId, payload.ToCategoryId);
        if (category is null)
            return $"A categoria \"{payload.ToCategoryName}\" não existe mais.";

        var refusal = AssistantRecategorization.CheckCategory(target, category)
                      ?? await AssistantRecategorization.CheckEditableAsync(_unitOfWork, userId, target);
        if (refusal is not null)
            return refusal;

        await ApplyAsync(userId, target, category.Id);
        return null;
    }

    public async Task<AssistantPendingActionResponseDto> CancelAsync(string userId, string actionId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        await _subscriptionService.EnsurePremiumAccessAsync(userId);

        var action = await LoadActionAsync(userId, actionId);
        var now = Now();

        switch (action.GetEffectiveStatus(now))
        {
            case AssistantPendingActionStatus.Confirmed:
                throw new AssistantActionConflictException(AlreadyConfirmedMessage);
            case AssistantPendingActionStatus.Cancelled:
            case AssistantPendingActionStatus.Expired:
                return Map(action, now);
        }

        if (!await _unitOfWork.AssistantPendingActions.TryChangeStatusAsync(
                action.Id, userId, AssistantPendingActionStatus.Pending, AssistantPendingActionStatus.Cancelled, now, now, null))
        {
            // Confirmada ou cancelada por outra requisição entre a leitura e a troca
            var current = await LoadActionAsync(userId, actionId);
            if (current.Status == AssistantPendingActionStatus.Confirmed)
                throw new AssistantActionConflictException(AlreadyConfirmedMessage);
            return Map(current, Now());
        }

        action.Status = AssistantPendingActionStatus.Cancelled;
        action.ResolvedAt = now;
        action.UpdatedAt = now;

        _logger.LogInformation(
            "Proposta do assistente cancelada: {ActionId}, mensagem {MessageId}, tipo {ActionType}",
            action.Id, action.MessageId, action.Type);

        return Map(action, now);
    }

    /// <summary>Monta o cartão de confirmação a partir da proposta gravada.</summary>
    public static AssistantPendingActionResponseDto Map(AssistantPendingAction action, DateTime nowUtc)
        => Map(action.Id, action.MessageId, action.Type, action.Payload, action.Items, action.ExpiresAt, action.GetEffectiveStatus(nowUtc), action.ResolvedAt);

    /// <summary>
    /// Monta o cartão a partir da cópia guardada na resposta. Sem a proposta (já apagada pelo índice
    /// TTL por ter vencido pendente), o cartão aparece como expirado, com os itens da cópia.
    /// </summary>
    public static AssistantPendingActionResponseDto Map(
        AssistantActionProposal proposal,
        string messageId,
        AssistantPendingAction? action,
        DateTime nowUtc)
        => action is null
            ? Map(proposal.ActionId, messageId, proposal.Type, proposal.Payload, proposal.Items, proposal.ExpiresAt, AssistantPendingActionStatus.Expired, null)
            : Map(action, nowUtc);

    /// <summary>Cópia da proposta guardada na resposta do assistente.</summary>
    public static AssistantActionProposal ToProposal(AssistantPendingAction action) => new()
    {
        ActionId = action.Id,
        Type = action.Type,
        Payload = action.Payload,
        Items = [.. action.Items],
        ExpiresAt = action.ExpiresAt
    };

    private static AssistantPendingActionResponseDto Map(
        string id,
        string messageId,
        AssistantPendingActionType type,
        AssistantRecategorizationPayload payload,
        IReadOnlyCollection<AssistantRecategorizationItem> items,
        DateTime expiresAt,
        AssistantPendingActionStatus status,
        DateTime? resolvedAt) => new()
    {
        Id = id,
        MessageId = messageId,
        Type = type.ToString(),
        Status = status.ToString(),
        // No lote os dados da transação estão nos itens; o Payload fica com o valor padrão
        Source = type == AssistantPendingActionType.RecategorizeBatch ? string.Empty : payload.Source.ToString(),
        Description = payload.Description,
        Date = payload.Date,
        Amount = payload.Amount,
        Currency = payload.Currency,
        Installments = payload.Installments,
        FromCategoryName = payload.FromCategoryName,
        ToCategoryName = payload.ToCategoryName,
        ExpiresAt = expiresAt,
        ResolvedAt = resolvedAt,
        Items = items.Select(MapItem).ToList()
    };

    private static AssistantPendingActionItemResponseDto MapItem(AssistantRecategorizationItem item) => new()
    {
        TransactionId = item.Payload.TransactionId,
        Source = item.Payload.Source.ToString(),
        Description = item.Payload.Description,
        Date = item.Payload.Date,
        Amount = item.Payload.Amount,
        Currency = item.Payload.Currency,
        Installments = item.Payload.Installments,
        FromCategoryName = item.Payload.FromCategoryName,
        ToCategoryName = item.Payload.ToCategoryName,
        Status = item.Status.ToString(),
        FailureMessage = item.FailureMessage
    };

    /// <summary>Recusa a confirmação de proposta cancelada ou vencida; confirmada segue (idempotência).</summary>
    private static void EnsureCanConfirm(AssistantPendingAction action, DateTime nowUtc)
    {
        switch (action.GetEffectiveStatus(nowUtc))
        {
            case AssistantPendingActionStatus.Cancelled:
                throw new AssistantActionConflictException(CancelledMessage);
            case AssistantPendingActionStatus.Expired:
                throw new AssistantActionConflictException(ExpiredMessage);
        }
    }

    /// <summary>
    /// Grava a nova categoria: transação de conta pelo serviço da edição manual, com os mesmos valores;
    /// compra de cartão pela troca só de categoria, que não toca no valor.
    /// </summary>
    private async Task ApplyAsync(string userId, AssistantRecategorizationTarget target, string categoryId)
    {
        if (target.Source == AssistantTransactionSource.Account)
        {
            var transaction = target.AccountTransaction!;
            await _transactionService.UpdateAsync(userId, transaction.Id, new CreateTransactionRequestDto
            {
                AccountId = transaction.AccountId,
                CategoryId = categoryId,
                Type = transaction.Type,
                Amount = transaction.Amount,
                Date = transaction.Date,
                Description = transaction.Description,
                Tags = transaction.Tags,
                Notes = transaction.Notes,
                ToAccountId = transaction.ToAccountId,
                Status = transaction.Status,
                ClientRequestId = transaction.ClientRequestId,
                Source = transaction.Source,
                ExternalId = transaction.ExternalId,
                OpenBankingCategoryId = transaction.OpenBankingCategoryId
            });
            return;
        }

        // Compra de cartão: só a categoria, em todas as parcelas e em qualquer fatura; valor, datas e
        // total das faturas não mudam (a edição da tela bloqueia faturas fechadas por mexer neles)
        await _creditCardTransactionService.UpdateCategoryAsync(userId, target.CardTransaction!.Id, categoryId);
    }

    private async Task<AssistantPendingAction> LoadActionAsync(string userId, string actionId)
    {
        if (!ObjectId.TryParse(actionId, out _))
            throw new KeyNotFoundException(ActionNotFoundMessage);

        var action = await _unitOfWork.AssistantPendingActions.GetByIdAsync(actionId);
        if (action is null || action.UserId != userId)
            throw new KeyNotFoundException(ActionNotFoundMessage);

        return action;
    }

    private DateTime Now() => _timeProvider.GetUtcNow().UtcDateTime;
}
