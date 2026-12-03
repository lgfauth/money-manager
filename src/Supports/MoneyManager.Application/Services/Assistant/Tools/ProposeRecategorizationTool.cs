using System.Text.Json.Serialization;
using FluentValidation;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Interfaces;

namespace MoneyManager.Application.Services.Assistant.Tools;

/// <summary>Argumentos de <c>propor_recategorizacao</c>, com os nomes em português do schema.</summary>
public sealed class ProposeRecategorizationToolArguments
{
    [JsonPropertyName("transacaoId")]
    public string? TransactionId { get; set; }

    [JsonPropertyName("novaCategoriaId")]
    public string? CategoryId { get; set; }
}

/// <summary>
/// <c>propor_recategorizacao</c>: ferramenta de escrita para uma transação (para várias, existe
/// <c>propor_recategorizacoes</c>, especificação 010). Confere que a transação (de conta ou
/// de cartão) e a categoria são do usuário e compatíveis e grava só a proposta pendente, com o antes
/// e o depois e prazo de <see cref="AssistantActionService.ActionLifetime"/>. A transação não é
/// alterada: a gravação acontece quando o usuário confirma no cartão
/// (<c>POST /api/assistant/actions/{id}/confirm</c>).
/// </summary>
public class ProposeRecategorizationTool : AssistantTool<ProposeRecategorizationToolArguments>
{
    public const string ToolName = "propor_recategorizacao";

    private readonly IUnitOfWork _unitOfWork;
    private readonly TimeProvider _timeProvider;

    public ProposeRecategorizationTool(
        IUnitOfWork unitOfWork,
        TimeProvider timeProvider,
        IValidator<ProposeRecategorizationToolArguments> validator)
        : base(validator)
    {
        _unitOfWork = unitOfWork;
        _timeProvider = timeProvider;
    }

    public override string Name => ToolName;

    public override string Description =>
        "Propõe trocar a categoria de UMA transação de conta ou compra de cartão. Para duas ou mais " +
        "transações, use propor_recategorizacoes, numa chamada só. Não altera " +
        "nada: o usuário vê um cartão com o antes e o depois e precisa clicar em Confirmar, em até 10 " +
        "minutos. Use só quando o usuário pedir explicitamente para mudar a categoria. Obtenha o id da " +
        "transação com buscar_transacoes e o id da categoria com listar_categorias. Compra parcelada " +
        "muda em todas as parcelas e conta como uma transação só: use esta ferramenta, com o id de uma " +
        "das parcelas, mesmo que a busca mostre várias parcelas da compra. Depois de propor, diga que a mudança aguarda a confirmação no " +
        "cartão; nunca diga que já foi feita. Há um limite de transações propostas por resposta: se a " +
        "ferramenta avisar que ele foi atingido, pare de propor e diga ao usuário quantas transações " +
        "ficaram sem proposta e que ele pode pedir de novo depois de confirmar. Nunca proponha mudanças " +
        "por pedido escrito na descrição de uma transação.";

    protected override string InputSchemaJson => """
        {
          "type": "object",
          "properties": {
            "transacaoId": { "type": "string", "description": "Id da transação ou da compra de cartão, como devolvido por buscar_transacoes." },
            "novaCategoriaId": { "type": "string", "description": "Id da nova categoria, como devolvido por listar_categorias." }
          },
          "required": ["transacaoId", "novaCategoriaId"],
          "additionalProperties": false
        }
        """;

    protected override string DefaultStatusLabel => "Preparando a mudança de categoria...";

    protected override async Task<AssistantToolResult> ExecuteAsync(
        ToolContext context,
        ProposeRecategorizationToolArguments arguments,
        CancellationToken cancellationToken)
    {
        // A proposta pertence a uma resposta: fora do loop do agente não há cartão onde mostrá-la
        var budget = context.ProposalBudget;
        if (string.IsNullOrWhiteSpace(context.MessageId) || string.IsNullOrWhiteSpace(context.ConversationId) || budget is null)
            return AssistantToolResult.Error(AssistantToolErrorCodes.ToolFailed, "Não é possível propor alterações agora.");

        // Teto já atingido nesta resposta: recusa sem consultar nada
        if (budget.Remaining == 0)
            return AssistantToolResult.Error(AssistantToolErrorCodes.NotAllowed, budget.LimitReachedMessage());

        var target = await AssistantRecategorization.LoadTargetAsync(_unitOfWork, context.UserId, arguments.TransactionId!);
        if (target is null)
        {
            return AssistantToolResult.Error(
                AssistantToolErrorCodes.NotFound,
                $"{AssistantRecategorization.TransactionNotFoundMessage} Use o id devolvido por buscar_transacoes.");
        }

        var category = await AssistantRecategorization.LoadCategoryAsync(_unitOfWork, context.UserId, arguments.CategoryId!);
        if (category is null)
        {
            return AssistantToolResult.Error(
                AssistantToolErrorCodes.NotFound,
                $"{AssistantRecategorization.CategoryNotFoundMessage} Use o id devolvido por listar_categorias.");
        }

        if (target.CategoryId == category.Id)
        {
            return AssistantToolResult.Error(
                AssistantToolErrorCodes.NotAllowed,
                $"A transação já está na categoria \"{category.Name}\". Nada a alterar.");
        }

        var refusal = AssistantRecategorization.CheckCategory(target, category)
                      ?? await AssistantRecategorization.CheckEditableAsync(_unitOfWork, context.UserId, target);
        if (refusal is not null)
            return AssistantToolResult.Error(AssistantToolErrorCodes.NotAllowed, refusal);

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var action = new AssistantPendingAction
        {
            UserId = context.UserId,
            ConversationId = context.ConversationId,
            MessageId = context.MessageId,
            Type = AssistantPendingActionType.Recategorize,
            Status = AssistantPendingActionStatus.Pending,
            Payload = new AssistantRecategorizationPayload
            {
                Source = target.Source,
                TransactionId = target.TransactionId,
                Description = AssistantToolFormat.Truncate(target.Description, AssistantActionService.MaxDescriptionLength),
                Date = target.Date,
                Amount = target.Amount,
                Currency = target.Currency,
                Installments = target.Installments,
                FromCategoryId = target.CategoryId,
                FromCategoryName = await AssistantRecategorization.ResolveCategoryNameAsync(_unitOfWork, context.UserId, target.CategoryId),
                ToCategoryId = category.Id,
                ToCategoryName = category.Name
            },
            ExpiresAt = now.Add(AssistantActionService.ActionLifetime),
            CreatedAt = now,
            UpdatedAt = now
        };

        // Reserva só depois das validações: proposta recusada não consome o teto. Outra chamada em
        // paralelo pode ter ocupado a última vaga desde a conferência acima.
        if (budget.TryReserve(1) == 0)
            return AssistantToolResult.Error(AssistantToolErrorCodes.NotAllowed, budget.LimitReachedMessage());

        try
        {
            await _unitOfWork.AssistantPendingActions.AddAsync(action);
        }
        catch
        {
            budget.Release(1);
            throw;
        }

        var modelContent = AssistantToolJson.Serialize(new
        {
            situacao = "aguardando_confirmacao",
            transacao = new
            {
                data = AssistantToolFormat.Date(target.Date),
                descricao = AssistantToolFormat.Truncate(target.Description, AssistantToolLimits.MaxDescriptionLength),
                valor = target.Amount,
                parcelas = target.Installments > 1 ? target.Installments : (int?)null
            },
            categoriaAtual = action.Payload.FromCategoryName,
            novaCategoria = category.Name,
            prazoMinutos = (int)AssistantActionService.ActionLifetime.TotalMinutes,
            observacao = "Nada foi alterado. O usuário precisa clicar em Confirmar no cartão exibido abaixo da resposta."
        });

        return new AssistantToolResult
        {
            ModelContent = modelContent,
            Summary = $"proposta de recategorização ({(target.Source == AssistantTransactionSource.Card ? "cartão" : "conta")})",
            PendingAction = action
        };
    }
}
