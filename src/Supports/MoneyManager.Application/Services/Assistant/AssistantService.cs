using System.Diagnostics;
using System.Globalization;
using System.Text;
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
    /// Responde uma pergunta do usuário em streaming, pelos eventos de <paramref name="writer"/>.
    /// Sem <paramref name="conversationId"/>, cria a conversa. Antes de abrir o stream
    /// (<see cref="IAssistantEventWriter.OpenAsync"/>), recusa com exceção, nesta ordem: sem premium
    /// ativo (<see cref="PremiumRequiredException"/>), assistente indisponível
    /// (<see cref="AssistantUnavailableException"/>), limites de acesso do
    /// <see cref="IAssistantAccessService"/> (teto de custo, consentimento e cota), conversa
    /// inexistente (<see cref="KeyNotFoundException"/>) e outra pergunta do usuário em andamento
    /// (<see cref="AssistantQuestionInProgressException"/>). Durante a resposta, uma ferramenta de
    /// escrita só cria a proposta pendente (evento <c>pending_action</c>); a gravação é feita por
    /// <see cref="IAssistantActionService"/> quando o usuário confirma. Depois de aberto, falha do modelo,
    /// timeout e limite de voltas viram evento <c>error</c>; o fim normal é o evento <c>done</c>.
    /// Se o cliente cancelar, a pergunta sai de <c>Processing</c> e o cancelamento é propagado.
    /// </summary>
    Task AskAsync(
        string userId,
        string? conversationId,
        AssistantAskRequestDto request,
        IAssistantEventWriter writer,
        CancellationToken cancellationToken);
}

/// <summary>
/// Loop do agente: monta o contexto (prompt ativo, histórico só com texto e ferramentas), chama o
/// modelo em streaming, executa as ferramentas pedidas (em paralelo) e devolve os resultados até o
/// modelo responder só com texto, até <see cref="AssistantOptions.MaxIterations"/> voltas ou
/// <see cref="AssistantOptions.TimeoutSeconds"/> segundos. Emite <c>tool_start</c>, <c>tool_end</c>,
/// <c>pending_action</c> (proposta de alteração, que só é gravada quando o usuário confirma) e
/// <c>text_delta</c> durante o loop e <c>done</c> ou <c>error</c> no fim. Grava pergunta, resposta,
/// chamadas de ferramenta, cartões de confirmação, tokens, custo, latência e versão do prompt.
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

    public async Task AskAsync(
        string userId,
        string? conversationId,
        AssistantAskRequestDto request,
        IAssistantEventWriter writer,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        ArgumentNullException.ThrowIfNull(writer);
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
        var outcome = await RunLoopAsync(
            new LoopContext(userId, conversation.Id, answer.Id, settings.Model, prompt, writer),
            history, question, cancellationToken);
        stopwatch.Stop();

        answer.Content = outcome.Content;
        answer.Status = outcome.Status;
        answer.ErrorCode = outcome.ErrorCode;
        answer.ToolCalls = outcome.ToolCalls;
        answer.DisplayBlocks = outcome.DisplayBlocks;
        answer.ActionProposals = outcome.ActionProposals;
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

        // Evento final: done para resposta (inclusive recusa fora do domínio), error para falha
        AssistantStreamEvent final = answer.Status is AssistantMessageStatus.Ok or AssistantMessageStatus.Refused
            ? new AssistantDoneEvent(
                conversation.Id,
                answer.Id,
                answer.Status.ToString(),
                await _accessService.GetRemainingQuotaAsync(userId, settings),
                answer.CostUsd)
            : new AssistantErrorEvent(conversation.Id, answer.Id, answer.Status.ToString(), answer.ErrorCode ?? ErrorCodes.InternalError, answer.Content);

        await writer.WriteAsync(final, cancellationToken);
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
        LoopContext loop,
        IReadOnlyList<LlmMessage> history,
        string question,
        CancellationToken requestCancellation)
    {
        var outcome = new LoopOutcome();
        var answerText = new AnswerTextStream(OutOfDomainMarker);
        var messages = new List<LlmMessage>(history) { LlmMessage.UserText(question) };
        var toolContext = new ToolContext(loop.UserId)
        {
            ConversationId = loop.ConversationId,
            MessageId = loop.MessageId,
            ProposalBudget = new AssistantProposalBudget(_options.MaxRecategorizationsPerAnswer)
        };
        var systemContext = BuildSystemContext(hasHistory: history.Count > 0);
        var tools = _toolRegistry.GetDefinitions();

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(_options.TimeoutSeconds));
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(requestCancellation, timeout.Token);
        var cancellationToken = linked.Token;

        // Trecho de texto do modelo → evento text_delta, já sem o marcador de recusa e sem espaços nas pontas
        Task EmitText(string text, CancellationToken token)
            => loop.Writer.WriteAsync(new AssistantTextDeltaEvent(text), token);

        try
        {
            // A partir daqui as recusas viram evento: o cliente já recebeu o 200 e o stream
            await loop.Writer.OpenAsync(cancellationToken);

            while (outcome.Iterations < _options.MaxIterations)
            {
                outcome.Iterations++;
                var callStopwatch = Stopwatch.StartNew();
                var response = await _llmClient.StreamAsync(
                    new LlmRequest(loop.Model, loop.Prompt.Content, systemContext, tools, messages, _options.MaxOutputTokens),
                    (chunk, token) => answerText.AppendAsync(chunk, EmitText, token),
                    cancellationToken);
                outcome.Usage = outcome.Usage.Add(response.Usage);

                _logger.LogInformation(
                    "Assistente chamou o modelo: conversa {ConversationId}, mensagem {MessageId}, volta {Iteration}, " +
                    "parada {StopReason}, entrada {InputTokens}, saída {OutputTokens}, cache gravado {CacheCreationInputTokens}, " +
                    "cache lido {CacheReadInputTokens}, {DurationMs} ms",
                    loop.ConversationId, loop.MessageId, outcome.Iterations, response.RawStopReason, response.Usage.InputTokens,
                    response.Usage.OutputTokens, response.Usage.CacheCreationInputTokens, response.Usage.CacheReadInputTokens,
                    callStopwatch.ElapsedMilliseconds);

                switch (response.StopReason)
                {
                    case LlmStopReason.EndTurn:
                        await answerText.CompleteAsync(EmitText, cancellationToken);
                        return outcome.Finish(answerText.Text, answerText.IsRefusal);

                    case LlmStopReason.ToolUse:
                        var toolUses = response.Content.OfType<LlmToolUseBlock>().ToList();
                        if (toolUses.Count == 0)
                            return outcome.Fail(AssistantMessageStatus.Error, ErrorCodes.UnexpectedStop, ErrorMessage);

                        // Texto desta volta (ex.: "Vou consultar...") fica separado do texto da próxima
                        await answerText.EndTurnAsync(EmitText, cancellationToken);

                        // A resposta do modelo volta inteira (inclusive raciocínio), seguida dos resultados
                        messages.Add(new LlmMessage(LlmRole.Assistant, response.Content));
                        var results = await ExecuteToolsAsync(toolUses, toolContext, loop, outcome, cancellationToken);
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
                loop.ConversationId, loop.MessageId, ex.ErrorCode);
            return outcome.Fail(AssistantMessageStatus.Error, ex.ErrorCode, ErrorMessage);
        }
        catch (Exception ex) when (requestCancellation.IsCancellationRequested)
        {
            // Escrever para um cliente que já desconectou falha com erro de E/S, não com cancelamento
            _logger.LogInformation(ex,
                "Cliente desconectou durante a resposta do assistente: conversa {ConversationId}, mensagem {MessageId}",
                loop.ConversationId, loop.MessageId);
            return outcome.Fail(AssistantMessageStatus.Error, ErrorCodes.ClientCancelled, ErrorMessage);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "Erro inesperado no assistente: conversa {ConversationId}, mensagem {MessageId}, {ErrorCode}",
                loop.ConversationId, loop.MessageId, ErrorCodes.InternalError);
            return outcome.Fail(AssistantMessageStatus.Error, ErrorCodes.InternalError, ErrorMessage);
        }
    }

    /// <summary>
    /// Executa em paralelo as ferramentas de uma volta e devolve os resultados na mesma ordem. Emite
    /// todos os <c>tool_start</c> antes de executar e os <c>tool_end</c> na mesma ordem depois.
    /// </summary>
    private async Task<List<LlmContentBlock>> ExecuteToolsAsync(
        IReadOnlyList<LlmToolUseBlock> toolUses,
        ToolContext toolContext,
        LoopContext loop,
        LoopOutcome outcome,
        CancellationToken cancellationToken)
    {
        foreach (var toolUse in toolUses)
        {
            var label = _toolRegistry.GetStatusLabel(toolUse.Name, toolUse.Input);
            await loop.Writer.WriteAsync(new AssistantToolStartEvent(toolUse.Id, toolUse.Name, label), cancellationToken);
        }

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
                toolUse.Name, loop.ConversationId, loop.MessageId, !result.IsError, result.ErrorCode, durationMs);

            outcome.ToolCalls.Add(new AssistantToolCall
            {
                Name = toolUse.Name,
                ArgumentsJson = AssistantToolFormat.Truncate(toolUse.Input.GetRawText(), MaxArgumentsLength),
                ResultSummary = result.Summary,
                IsSuccess = !result.IsError,
                ErrorCode = result.ErrorCode,
                DurationMs = durationMs
            });

            // A tabela vai ao cliente só se também for gravada: reabrir a conversa mostra o mesmo
            AssistantDisplayBlockDto? display = null;
            if (!result.IsError && result.Display is not null && outcome.DisplayBlocks.Count < MaxDisplayBlocks)
            {
                outcome.DisplayBlocks.Add(result.Display);
                display = MapDisplayBlock(result.Display);
            }

            await loop.Writer.WriteAsync(new AssistantToolEndEvent(toolUse.Id, toolUse.Name, !result.IsError, display), cancellationToken);

            // Proposta de alteração: o cartão de confirmação é gravado na resposta para reabrir igual
            if (!result.IsError && result.PendingAction is not null)
            {
                outcome.ActionProposals.Add(AssistantActionService.ToProposal(result.PendingAction));
                var action = AssistantActionService.Map(result.PendingAction, _timeProvider.GetUtcNow().UtcDateTime);
                await loop.Writer.WriteAsync(new AssistantPendingActionEvent(toolUse.Id, action), cancellationToken);
            }

            blocks.Add(new LlmToolResultBlock(toolUse.Id, result.ModelContent, result.IsError));
        }

        return blocks;
    }

    /// <summary>
    /// Contexto enviado depois do prompt estável a cada pergunta: data e fuso (o modelo resolve
    /// datas relativas) e o marcador de recusa fora do domínio, lido pelo serviço. Numa conversa com
    /// histórico, avisa que as respostas anteriores vêm só com o texto: sem esse aviso, o modelo vê
    /// valores sem as consultas que os trouxeram e passa a dizer que eles não foram verificados.
    /// </summary>
    private string BuildSystemContext(bool hasHistory)
    {
        var today = AssistantToolFormat.TodayInBrazil(_timeProvider);
        var weekday = today.ToString("dddd", CultureInfo.GetCultureInfo("pt-BR"));

        return $"""
            # Contexto da conversa
            - Data atual: {AssistantToolFormat.Date(today)} ({weekday}).
            - Fuso horário: America/Sao_Paulo.
            - Quando recusar uma pergunta por estar fora das finanças do usuário no app, comece a resposta exatamente com {OutOfDomainMarker} e escreva a recusa logo depois. Não use esse marcador em nenhuma outra situação.{(hasHistory ? HistoryNote : string.Empty)}
            """;
    }

    /// <summary>Aviso do contexto para conversas com histórico (as consultas anteriores não são reenviadas).</summary>
    internal const string HistoryNote = """

        - As mensagens anteriores desta conversa aparecem só com o texto final das respostas: as consultas às ferramentas feitas nelas não são reenviadas, mas foram feitas. Não diga que respostas anteriores não foram verificadas nem as corrija por isso. Se precisar de um dado de antes (por exemplo, um id de transação), consulte de novo com as ferramentas.
        """;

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

        if (isNewConversation)
        {
            conversation.MessageCount = 2;
            conversation.LastMessageAt = answer.CreatedAt;
            conversation.UpdatedAt = answer.CreatedAt;
            await _unitOfWork.AssistantConversations.AddAsync(conversation);
        }
        else
        {
            // Atualização de campos: um renomear ou excluir feito durante a resposta não é desfeito
            await _unitOfWork.AssistantConversations.RecordMessagesAsync(conversation.Id, 2, answer.CreatedAt);
        }

        await _unitOfWork.SaveChangesAsync();
    }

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
        public List<AssistantActionProposal> ActionProposals { get; } = [];
        public AssistantMessageStatus Status { get; private set; }
        public string? ErrorCode { get; private set; }
        public string Content { get; private set; } = string.Empty;

        /// <summary>
        /// Resposta concluída. <paramref name="text"/> é exatamente o texto enviado em
        /// <c>text_delta</c>, já sem o marcador de recusa.
        /// </summary>
        public LoopOutcome Finish(string text, bool refused)
        {
            // Resposta vazia não tem o que mostrar ao usuário
            if (text.Length == 0)
                return Fail(AssistantMessageStatus.Error, ErrorCodes.UnexpectedStop, ErrorMessage);

            Status = refused ? AssistantMessageStatus.Refused : AssistantMessageStatus.Ok;
            Content = text;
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

    private sealed record LoopContext(
        string UserId,
        string ConversationId,
        string MessageId,
        string Model,
        AssistantPrompt Prompt,
        IAssistantEventWriter Writer);
}

/// <summary>
/// Texto da resposta enviado aos poucos (<c>text_delta</c>). Regras, para o texto gravado ser
/// exatamente a concatenação dos trechos enviados:
/// <list type="bullet">
/// <item>o marcador de recusa no início é retirado (o começo fica retido até dar para decidir);</item>
/// <item>espaços no início são ignorados e espaços no fim ficam retidos até chegar mais texto, então
/// a resposta termina sem espaços sobrando;</item>
/// <item>o texto de uma volta que pediu ferramentas fica separado do da próxima por uma linha em branco.</item>
/// </list>
/// </summary>
internal sealed class AnswerTextStream
{
    private const string TurnSeparator = "\n\n";

    private readonly string _refusalMarker;
    private readonly StringBuilder _sent = new();
    private readonly StringBuilder _undecided = new();
    private string _heldWhitespace = string.Empty;
    private bool _decided;

    public AnswerTextStream(string refusalMarker)
    {
        _refusalMarker = refusalMarker;
    }

    /// <summary>Texto já enviado ao cliente.</summary>
    public string Text => _sent.ToString();

    /// <summary>Verdadeiro quando a resposta começou com o marcador de recusa fora do domínio.</summary>
    public bool IsRefusal { get; private set; }

    public async Task AppendAsync(string chunk, Func<string, CancellationToken, Task> emit, CancellationToken cancellationToken)
    {
        if (_decided)
        {
            await SendAsync(chunk, emit, cancellationToken);
            return;
        }

        _undecided.Append(chunk);
        var start = _undecided.ToString().TrimStart();
        if (start.Length == 0 || (start.Length < _refusalMarker.Length && _refusalMarker.StartsWith(start, StringComparison.Ordinal)))
            return; // ainda pode ser o marcador: espera mais texto

        await DecideAsync(start, emit, cancellationToken);
    }

    /// <summary>Fim de uma volta com ferramentas: o próximo texto começa depois de uma linha em branco.</summary>
    public async Task EndTurnAsync(Func<string, CancellationToken, Task> emit, CancellationToken cancellationToken)
    {
        await CompleteAsync(emit, cancellationToken);
        if (_sent.Length > 0)
            _heldWhitespace = TurnSeparator;
    }

    /// <summary>Fim da resposta: libera um começo retido que não chegou a formar o marcador.</summary>
    public async Task CompleteAsync(Func<string, CancellationToken, Task> emit, CancellationToken cancellationToken)
    {
        if (_decided)
            return;

        var start = _undecided.ToString().TrimStart();
        if (start.Length > 0)
            await DecideAsync(start, emit, cancellationToken);
    }

    private async Task DecideAsync(string start, Func<string, CancellationToken, Task> emit, CancellationToken cancellationToken)
    {
        _decided = true;
        _undecided.Clear();

        if (start.StartsWith(_refusalMarker, StringComparison.Ordinal))
        {
            IsRefusal = true;
            start = start[_refusalMarker.Length..];
        }

        await SendAsync(start, emit, cancellationToken);
    }

    private async Task SendAsync(string text, Func<string, CancellationToken, Task> emit, CancellationToken cancellationToken)
    {
        if (_sent.Length == 0)
            text = text.TrimStart();

        var content = text.TrimEnd();
        if (content.Length == 0)
        {
            if (_sent.Length > 0)
                _heldWhitespace += text;
            return;
        }

        var output = _heldWhitespace + content;
        _heldWhitespace = text[content.Length..];
        _sent.Append(output);
        await emit(output, cancellationToken);
    }
}
