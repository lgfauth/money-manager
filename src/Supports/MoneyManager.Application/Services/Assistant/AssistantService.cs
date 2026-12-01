using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.Logging;
using MongoDB.Bson;
using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.DTOs.Response;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Exceptions;
using MoneyManager.Domain.Interfaces;

namespace MoneyManager.Application.Services.Assistant;

public interface IAssistantService
{
    /// <summary>
    /// Responde uma pergunta do usuário. Sem <paramref name="conversationId"/>, cria a conversa.
    /// Recusa com exceção antes de chamar o modelo, nesta ordem: sem premium ativo
    /// (<see cref="PremiumRequiredException"/>), assistente indisponível
    /// (<see cref="AssistantUnavailableException"/>), limites de acesso do
    /// <see cref="IAssistantAccessService"/> (teto de custo, consentimento e cota), conversa
    /// inexistente (<see cref="KeyNotFoundException"/>) e outra pergunta do usuário em andamento
    /// (<see cref="AssistantQuestionInProgressException"/>). Depois disso, falha do modelo, timeout
    /// e limite de voltas viram resposta amigável com o status correspondente.
    /// </summary>
    Task<AssistantAnswerResponseDto> AskAsync(
        string userId,
        string? conversationId,
        AssistantAskRequestDto request,
        CancellationToken cancellationToken);
}

/// <summary>
/// Loop do agente: monta o contexto (prompt ativo, histórico só com texto e ferramentas), chama o
/// modelo, executa as ferramentas pedidas (em paralelo) e devolve os resultados até o modelo
/// responder só com texto, até <see cref="AssistantOptions.MaxIterations"/> voltas ou
/// <see cref="AssistantOptions.TimeoutSeconds"/> segundos. Grava pergunta, resposta, chamadas de
/// ferramenta, tokens, custo, latência e versão do prompt.
/// </summary>
public class AssistantService : IAssistantService
{
    /// <summary>
    /// Marcador que o modelo põe no início de uma recusa fora do domínio; o serviço o retira do
    /// texto e grava o status <see cref="AssistantMessageStatus.Refused"/>.
    /// </summary>
    public const string OutOfDomainMarker = "[FORA_DO_DOMINIO]";

    public const int MaxTitleLength = 60;
    public const int MaxDisplayBlocks = 5;
    private const int MaxArgumentsLength = 2000;

    public const string TimeoutMessage =
        "Não consegui concluir a resposta a tempo. Tente de novo com uma pergunta mais específica.";
    public const string ErrorMessage =
        "Não consegui responder agora. Tente novamente em instantes.";
    public const string TruncatedMessage =
        "A resposta ficou longa demais e foi interrompida. Tente uma pergunta mais específica.";
    public const string ProviderRefusalMessage =
        "Não posso ajudar com esse pedido. Pergunte sobre seus gastos, saldos, faturas ou categorias.";

    /// <summary>Códigos técnicos gravados em <c>AssistantMessage.ErrorCode</c>.</summary>
    public static class ErrorCodes
    {
        public const string Timeout = "timeout";
        public const string MaxIterations = "max_iterations";
        public const string ProviderRefusal = "provider_refusal";
        public const string MaxTokens = "max_tokens";
        public const string UnexpectedStop = "unexpected_stop";
        public const string ClientCancelled = "client_cancelled";
        public const string InternalError = "internal_error";

        /// <summary>Pergunta presa em processamento além do prazo, liberada antes de uma nova.</summary>
        public const string StaleProcessing = "stale_processing";
    }

    private readonly IUnitOfWork _unitOfWork;
    private readonly ISubscriptionService _subscriptionService;
    private readonly IAssistantAccessService _accessService;
    private readonly IToolRegistry _toolRegistry;
    private readonly ILlmClient _llmClient;
    private readonly IAssistantCostCalculator _costCalculator;
    private readonly AssistantOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<AssistantService> _logger;

    public AssistantService(
        IUnitOfWork unitOfWork,
        ISubscriptionService subscriptionService,
        IAssistantAccessService accessService,
        IToolRegistry toolRegistry,
        ILlmClient llmClient,
        IAssistantCostCalculator costCalculator,
        AssistantOptions options,
        TimeProvider timeProvider,
        ILogger<AssistantService> logger)
    {
        _unitOfWork = unitOfWork;
        _subscriptionService = subscriptionService;
        _accessService = accessService;
        _toolRegistry = toolRegistry;
        _llmClient = llmClient;
        _costCalculator = costCalculator;
        _options = options;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<AssistantAnswerResponseDto> AskAsync(
        string userId,
        string? conversationId,
        AssistantAskRequestDto request,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        var question = request.Question.Trim();

        // Premium verificado no banco a cada pergunta: a revogação vale na requisição seguinte
        await _subscriptionService.EnsurePremiumAccessAsync(userId);

        // Configurações lidas a cada pergunta, sem cache: alteração no Backoffice vale na seguinte
        var settings = await _unitOfWork.AssistantSettings.GetAsync();
        if (settings is null || !settings.Enabled || string.IsNullOrWhiteSpace(settings.Model))
            throw new AssistantUnavailableException();

        if (!_llmClient.IsConfigured)
            throw new AssistantUnavailableException();

        var prompt = await _unitOfWork.AssistantPrompts.GetActiveAsync()
            ?? throw new AssistantUnavailableException();

        // Teto de custo do mês, consentimento e cota do dia (calendário de Brasília)
        await _accessService.EnsureCanAskAsync(userId, settings);

        var conversation = await LoadConversationAsync(userId, conversationId);
        var history = conversation is null ? [] : await LoadHistoryAsync(userId, conversation.Id);

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var isNewConversation = conversation is null;
        conversation ??= new AssistantConversation
        {
            UserId = userId,
            Title = BuildTitle(question),
            CreatedAt = now
        };

        // A pergunta nasce em Processing; o índice único parcial impede duas simultâneas do usuário
        // (o repositório converte a chave duplicada em AssistantQuestionInProgressException → 409)
        var userMessage = new AssistantMessage
        {
            ConversationId = conversation.Id,
            UserId = userId,
            Role = AssistantMessageRole.User,
            Content = question,
            Status = AssistantMessageStatus.Processing,
            Model = settings.Model,
            PromptVersion = prompt.Version,
            CreatedAt = now,
            UpdatedAt = now
        };
        await _unitOfWork.AssistantMessages.AddAsync(userMessage);

        var answer = new AssistantMessage
        {
            ConversationId = conversation.Id,
            UserId = userId,
            Role = AssistantMessageRole.Assistant,
            Model = settings.Model,
            PromptVersion = prompt.Version
        };

        var stopwatch = Stopwatch.StartNew();
        var outcome = await RunLoopAsync(userId, conversation.Id, answer.Id, settings.Model, prompt, history, question, cancellationToken);
        stopwatch.Stop();

        answer.Content = outcome.Content;
        answer.Status = outcome.Status;
        answer.ErrorCode = outcome.ErrorCode;
        answer.ToolCalls = outcome.ToolCalls;
        answer.DisplayBlocks = outcome.DisplayBlocks;
        answer.InputTokens = outcome.Usage.InputTokens;
        answer.OutputTokens = outcome.Usage.OutputTokens;
        answer.CacheCreationInputTokens = outcome.Usage.CacheCreationInputTokens;
        answer.CacheReadInputTokens = outcome.Usage.CacheReadInputTokens;
        answer.CostUsd = _costCalculator.CalculateCostUsd(settings.Model, outcome.Usage);
        answer.LatencyMs = stopwatch.ElapsedMilliseconds;
        answer.Iterations = outcome.Iterations;
        answer.CreatedAt = answer.UpdatedAt = _timeProvider.GetUtcNow().UtcDateTime;

        await PersistAsync(conversation, isNewConversation, userMessage, answer);

        _logger.LogInformation(
            "Assistente respondeu: conversa {ConversationId}, mensagem {MessageId}, status {Status}, {ErrorCode}, " +
            "{Iterations} voltas, {ToolCallCount} ferramentas, {LatencyMs} ms",
            conversation.Id, answer.Id, answer.Status, answer.ErrorCode, answer.Iterations, answer.ToolCalls.Count, answer.LatencyMs);

        // Cancelamento pelo cliente: a pergunta já saiu de Processing; não há a quem responder
        if (outcome.ErrorCode == ErrorCodes.ClientCancelled)
            throw new OperationCanceledException(cancellationToken);

        return MapResponse(conversation.Id, answer);
    }

    private async Task<AssistantConversation?> LoadConversationAsync(string userId, string? conversationId)
    {
        if (conversationId is null)
            return null;

        if (!ObjectId.TryParse(conversationId, out _))
            throw new KeyNotFoundException("Conversa não encontrada.");

        var conversation = await _unitOfWork.AssistantConversations.GetByIdAsync(conversationId);
        if (conversation is null || conversation.UserId != userId || conversation.IsDeleted)
            throw new KeyNotFoundException("Conversa não encontrada.");

        return conversation;
    }

    /// <summary>
    /// Últimas mensagens concluídas da conversa, só com texto: perguntas e respostas com erro ou
    /// timeout ficam de fora, e o histórico sempre começa por uma pergunta.
    /// </summary>
    private async Task<List<LlmMessage>> LoadHistoryAsync(string userId, string conversationId)
    {
        if (_options.HistoryMessages <= 0)
            return [];

        var recent = await _unitOfWork.AssistantMessages.GetRecentByConversationAsync(
            userId, conversationId, _options.HistoryMessages * 2);

        var completed = recent
            .Where(message => message.Status is AssistantMessageStatus.Ok or AssistantMessageStatus.Refused)
            .Where(message => !string.IsNullOrWhiteSpace(message.Content))
            .TakeLast(_options.HistoryMessages)
            .SkipWhile(message => message.Role != AssistantMessageRole.User)
            .ToList();

        return completed
            .Select(message => message.Role == AssistantMessageRole.User
                ? LlmMessage.UserText(message.Content)
                : LlmMessage.AssistantText(message.Content))
            .ToList();
    }

    private async Task<LoopOutcome> RunLoopAsync(
        string userId,
        string conversationId,
        string messageId,
        string model,
        AssistantPrompt prompt,
        IReadOnlyList<LlmMessage> history,
        string question,
        CancellationToken requestCancellation)
    {
        var outcome = new LoopOutcome();
        var messages = new List<LlmMessage>(history) { LlmMessage.UserText(question) };
        var toolContext = new ToolContext(userId);
        var systemContext = BuildSystemContext();
        var tools = _toolRegistry.GetDefinitions();

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(_options.TimeoutSeconds));
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(requestCancellation, timeout.Token);
        var cancellationToken = linked.Token;

        try
        {
            while (outcome.Iterations < _options.MaxIterations)
            {
                outcome.Iterations++;
                var callStopwatch = Stopwatch.StartNew();
                var response = await _llmClient.CompleteAsync(
                    new LlmRequest(model, prompt.Content, systemContext, tools, messages, _options.MaxOutputTokens),
                    cancellationToken);
                outcome.Usage = outcome.Usage.Add(response.Usage);

                _logger.LogInformation(
                    "Assistente chamou o modelo: conversa {ConversationId}, mensagem {MessageId}, volta {Iteration}, " +
                    "parada {StopReason}, entrada {InputTokens}, saída {OutputTokens}, cache gravado {CacheCreationInputTokens}, " +
                    "cache lido {CacheReadInputTokens}, {DurationMs} ms",
                    conversationId, messageId, outcome.Iterations, response.RawStopReason, response.Usage.InputTokens,
                    response.Usage.OutputTokens, response.Usage.CacheCreationInputTokens, response.Usage.CacheReadInputTokens,
                    callStopwatch.ElapsedMilliseconds);

                switch (response.StopReason)
                {
                    case LlmStopReason.EndTurn:
                        return outcome.Finish(ExtractText(response));

                    case LlmStopReason.ToolUse:
                        var toolUses = response.Content.OfType<LlmToolUseBlock>().ToList();
                        if (toolUses.Count == 0)
                            return outcome.Fail(AssistantMessageStatus.Error, ErrorCodes.UnexpectedStop, ErrorMessage);

                        // A resposta do modelo volta inteira (inclusive raciocínio), seguida dos resultados
                        messages.Add(new LlmMessage(LlmRole.Assistant, response.Content));
                        var results = await ExecuteToolsAsync(toolUses, toolContext, conversationId, messageId, outcome, cancellationToken);
                        messages.Add(new LlmMessage(LlmRole.User, results));
                        break;

                    case LlmStopReason.Refusal:
                        return outcome.Fail(AssistantMessageStatus.Error, ErrorCodes.ProviderRefusal, ProviderRefusalMessage);

                    case LlmStopReason.MaxTokens:
                        return outcome.Fail(AssistantMessageStatus.Error, ErrorCodes.MaxTokens, TruncatedMessage);

                    default:
                        return outcome.Fail(AssistantMessageStatus.Error, ErrorCodes.UnexpectedStop, ErrorMessage);
                }
            }

            return outcome.Fail(AssistantMessageStatus.Timeout, ErrorCodes.MaxIterations, TimeoutMessage);
        }
        catch (OperationCanceledException) when (requestCancellation.IsCancellationRequested)
        {
            return outcome.Fail(AssistantMessageStatus.Error, ErrorCodes.ClientCancelled, ErrorMessage);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            return outcome.Fail(AssistantMessageStatus.Timeout, ErrorCodes.Timeout, TimeoutMessage);
        }
        catch (LlmException ex)
        {
            _logger.LogWarning(
                "Falha do provedor no assistente: conversa {ConversationId}, mensagem {MessageId}, {ErrorCode}",
                conversationId, messageId, ex.ErrorCode);
            return outcome.Fail(AssistantMessageStatus.Error, ex.ErrorCode, ErrorMessage);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "Erro inesperado no assistente: conversa {ConversationId}, mensagem {MessageId}, {ErrorCode}",
                conversationId, messageId, ErrorCodes.InternalError);
            return outcome.Fail(AssistantMessageStatus.Error, ErrorCodes.InternalError, ErrorMessage);
        }
    }

    /// <summary>Executa em paralelo as ferramentas de uma volta e devolve os resultados na mesma ordem.</summary>
    private async Task<List<LlmContentBlock>> ExecuteToolsAsync(
        IReadOnlyList<LlmToolUseBlock> toolUses,
        ToolContext toolContext,
        string conversationId,
        string messageId,
        LoopOutcome outcome,
        CancellationToken cancellationToken)
    {
        var executions = await Task.WhenAll(toolUses.Select(async toolUse =>
        {
            var stopwatch = Stopwatch.StartNew();
            var result = await _toolRegistry.ExecuteAsync(toolUse.Name, toolContext, toolUse.Input, cancellationToken);
            return (ToolUse: toolUse, Result: result, DurationMs: stopwatch.ElapsedMilliseconds);
        }));

        var blocks = new List<LlmContentBlock>(executions.Length);
        foreach (var (toolUse, result, durationMs) in executions)
        {
            _logger.LogInformation(
                "Assistente executou ferramenta {ToolName}: conversa {ConversationId}, mensagem {MessageId}, " +
                "sucesso {IsSuccess}, {ErrorCode}, {DurationMs} ms",
                toolUse.Name, conversationId, messageId, !result.IsError, result.ErrorCode, durationMs);

            outcome.ToolCalls.Add(new AssistantToolCall
            {
                Name = toolUse.Name,
                ArgumentsJson = AssistantToolFormat.Truncate(toolUse.Input.GetRawText(), MaxArgumentsLength),
                ResultSummary = result.Summary,
                IsSuccess = !result.IsError,
                ErrorCode = result.ErrorCode,
                DurationMs = durationMs
            });

            if (!result.IsError && result.Display is not null && outcome.DisplayBlocks.Count < MaxDisplayBlocks)
                outcome.DisplayBlocks.Add(result.Display);

            blocks.Add(new LlmToolResultBlock(toolUse.Id, result.ModelContent, result.IsError));
        }

        return blocks;
    }

    /// <summary>
    /// Contexto enviado depois do prompt estável a cada pergunta: data e fuso (o modelo resolve
    /// datas relativas) e o marcador de recusa fora do domínio, lido pelo serviço.
    /// </summary>
    private string BuildSystemContext()
    {
        var today = AssistantToolFormat.TodayInBrazil(_timeProvider);
        var weekday = today.ToString("dddd", CultureInfo.GetCultureInfo("pt-BR"));

        return $"""
            # Contexto da conversa
            - Data atual: {AssistantToolFormat.Date(today)} ({weekday}).
            - Fuso horário: America/Sao_Paulo.
            - Quando recusar uma pergunta por estar fora das finanças do usuário no app, comece a resposta exatamente com {OutOfDomainMarker} e escreva a recusa logo depois. Não use esse marcador em nenhuma outra situação.
            """;
    }

    private static string ExtractText(LlmResponse response)
        => string.Concat(response.Content.OfType<LlmTextBlock>().Select(block => block.Text)).Trim();

    private static string BuildTitle(string question)
    {
        var singleLine = string.Join(' ', question.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return singleLine.Length <= MaxTitleLength ? singleLine : singleLine[..MaxTitleLength].TrimEnd();
    }

    private async Task PersistAsync(
        AssistantConversation conversation,
        bool isNewConversation,
        AssistantMessage userMessage,
        AssistantMessage answer)
    {
        await _unitOfWork.AssistantMessages.AddAsync(answer);

        // A pergunta recebe o resultado final; é isso que libera o índice de "uma pergunta por vez"
        userMessage.Status = answer.Status;
        userMessage.ErrorCode = answer.ErrorCode;
        userMessage.UpdatedAt = answer.CreatedAt;
        await _unitOfWork.AssistantMessages.UpdateAsync(userMessage);

        conversation.MessageCount += 2;
        conversation.LastMessageAt = answer.CreatedAt;
        conversation.UpdatedAt = answer.CreatedAt;

        if (isNewConversation)
            await _unitOfWork.AssistantConversations.AddAsync(conversation);
        else
            await _unitOfWork.AssistantConversations.UpdateAsync(conversation);

        await _unitOfWork.SaveChangesAsync();
    }

    private static AssistantAnswerResponseDto MapResponse(string conversationId, AssistantMessage answer) => new()
    {
        ConversationId = conversationId,
        MessageId = answer.Id,
        Status = answer.Status.ToString(),
        Content = answer.Content,
        DisplayBlocks = answer.DisplayBlocks.Select(MapDisplayBlock).ToList()
    };

    internal static AssistantDisplayBlockDto MapDisplayBlock(AssistantDisplayBlock block) => new()
    {
        ToolName = block.ToolName,
        Title = block.Title,
        Columns = block.Columns
            .Select(column => new AssistantDisplayColumnDto { Key = column.Key, Label = column.Label, Kind = column.Kind })
            .ToList(),
        Rows = block.Rows.Select(row => new Dictionary<string, string?>(row)).ToList(),
        Source = block.Source is null
            ? null
            : new AssistantDisplaySourceDto
            {
                ItemCount = block.Source.ItemCount,
                StartDate = block.Source.StartDate,
                EndDate = block.Source.EndDate,
                CategoryId = block.Source.CategoryId,
                AccountId = block.Source.AccountId,
                TransactionType = block.Source.TransactionType,
                Tab = block.Source.Tab,
                HasTextFilter = block.Source.HasTextFilter
            }
    };

    /// <summary>Estado acumulado do loop de uma pergunta.</summary>
    private sealed class LoopOutcome
    {
        public int Iterations { get; set; }
        public AssistantTokenUsage Usage { get; set; }
        public List<AssistantToolCall> ToolCalls { get; } = [];
        public List<AssistantDisplayBlock> DisplayBlocks { get; } = [];
        public AssistantMessageStatus Status { get; private set; }
        public string? ErrorCode { get; private set; }
        public string Content { get; private set; } = string.Empty;

        public LoopOutcome Finish(string text)
        {
            var refused = text.StartsWith(OutOfDomainMarker, StringComparison.Ordinal);
            var cleaned = text.Replace(OutOfDomainMarker, string.Empty, StringComparison.Ordinal).Trim();

            // Resposta vazia não tem o que mostrar ao usuário
            if (cleaned.Length == 0)
                return Fail(AssistantMessageStatus.Error, ErrorCodes.UnexpectedStop, ErrorMessage);

            Status = refused ? AssistantMessageStatus.Refused : AssistantMessageStatus.Ok;
            Content = cleaned;
            return this;
        }

        public LoopOutcome Fail(AssistantMessageStatus status, string errorCode, string friendlyMessage)
        {
            Status = status;
            ErrorCode = errorCode;
            Content = friendlyMessage;
            return this;
        }
    }
}
