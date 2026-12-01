using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.Services;
using MoneyManager.Application.Services.Assistant;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Exceptions;
using MoneyManager.Domain.Interfaces;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace MoneyManager.Tests.Application.Services.Assistant;

public class AssistantServiceTests
{
    private const string UserId = "user-a";
    private const string Model = "claude-haiku-5-5";
    private const string ConversationId = "64b7f0c2a1b2c3d4e5f60718";

    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly IAssistantMessageRepository _messages = Substitute.For<IAssistantMessageRepository>();
    private readonly IAssistantConversationRepository _conversations = Substitute.For<IAssistantConversationRepository>();
    private readonly IAssistantSettingsRepository _settings = Substitute.For<IAssistantSettingsRepository>();
    private readonly IAssistantPromptRepository _prompts = Substitute.For<IAssistantPromptRepository>();
    private readonly ISubscriptionService _subscriptions = Substitute.For<ISubscriptionService>();
    private readonly IAssistantAccessService _access = Substitute.For<IAssistantAccessService>();
    private readonly IToolRegistry _tools = Substitute.For<IToolRegistry>();
    private readonly FakeLlmClient _llm = new();
    private readonly List<AssistantMessage> _addedMessages = [];
    private readonly List<AssistantConversation> _addedConversations = [];

    private readonly AssistantOptions _options = new()
    {
        MaxIterations = 6,
        TimeoutSeconds = 30,
        HistoryMessages = 4,
        MaxOutputTokens = 1024,
        Pricing =
        {
            [Model] = new AssistantModelPricing
            {
                InputPerMillionTokens = 1m,
                OutputPerMillionTokens = 5m,
                CacheWritePerMillionTokens = 1.25m,
                CacheReadPerMillionTokens = 0.1m
            }
        }
    };

    private static readonly AssistantToolDefinition SearchDefinition =
        new("buscar_transacoes", "Busca", JsonSerializer.SerializeToElement(new { type = "object" }));

    public AssistantServiceTests()
    {
        _unitOfWork.AssistantMessages.Returns(_messages);
        _unitOfWork.AssistantConversations.Returns(_conversations);
        _unitOfWork.AssistantSettings.Returns(_settings);
        _unitOfWork.AssistantPrompts.Returns(_prompts);

        _settings.GetAsync().Returns(new AssistantSettings { Enabled = true, Model = Model });
        _prompts.GetActiveAsync().Returns(new AssistantPrompt { Version = 3, Content = "Prompt ativo", IsActive = true });
        _messages.AddAsync(Arg.Any<AssistantMessage>()).Returns(call =>
        {
            _addedMessages.Add(call.Arg<AssistantMessage>());
            return call.Arg<AssistantMessage>();
        });
        _conversations.AddAsync(Arg.Any<AssistantConversation>()).Returns(call =>
        {
            _addedConversations.Add(call.Arg<AssistantConversation>());
            return call.Arg<AssistantConversation>();
        });
        _tools.GetDefinitions().Returns([SearchDefinition]);
    }

    private AssistantService CreateService() => new(
        _unitOfWork,
        _subscriptions,
        _access,
        _tools,
        _llm,
        new AssistantCostCalculator(_options),
        _options,
        AssistantToolScenario.Time,
        NullLogger<AssistantService>.Instance);

    private Task<MoneyManager.Application.DTOs.Response.AssistantAnswerResponseDto> AskAsync(
        string question = "Quanto gastei em outubro?",
        string? conversationId = null,
        CancellationToken cancellationToken = default)
        => CreateService().AskAsync(UserId, conversationId, new AssistantAskRequestDto { Question = question }, cancellationToken);

    private AssistantMessage UserMessage => _addedMessages.Single(m => m.Role == AssistantMessageRole.User);
    private AssistantMessage Answer => _addedMessages.Single(m => m.Role == AssistantMessageRole.Assistant);

    private static LlmResponse Text(string text, LlmStopReason stop = LlmStopReason.EndTurn, AssistantTokenUsage usage = default)
        => new([new LlmTextBlock(text)], stop, stop.ToString(), usage);

    private static LlmResponse ToolUse(params (string Id, string Name, object Input)[] calls)
        => new(
            [
                new LlmThinkingBlock("", "sig"),
                .. calls.Select(call => (LlmContentBlock)new LlmToolUseBlock(call.Id, call.Name, JsonSerializer.SerializeToElement(call.Input)))
            ],
            LlmStopReason.ToolUse,
            "tool_use",
            new AssistantTokenUsage(100, 20, 1000, 0));

    private static AssistantToolResult ToolSuccess(string summary = "3 lançamentos")
        => AssistantToolResult.Success(
            "{\"total\":10}",
            summary,
            new AssistantDisplayBlock { ToolName = "buscar_transacoes", Title = "Transações", Rows = [new() { ["amount"] = "10.00" }] },
            new AssistantDisplaySource { ItemCount = 3 });

    // --- Caminho feliz ---

    [Fact]
    public async Task AskAsync_WhenToolIsNeeded_ShouldRunLoopAndPersistEverything()
    {
        // Arrange
        _llm.Enqueue(ToolUse(("toolu_1", "buscar_transacoes", new { dataInicio = "2026-10-01", dataFim = "2026-10-31" })));
        _llm.Enqueue(Text("Você gastou R$ 10,00.", usage: new AssistantTokenUsage(150, 30, 0, 1000)));
        _tools.ExecuteAsync("buscar_transacoes", Arg.Any<ToolContext>(), Arg.Any<JsonElement>(), Arg.Any<CancellationToken>())
            .Returns(ToolSuccess());

        // Act
        var response = await AskAsync();

        // Assert: resposta
        Assert.Equal("Ok", response.Status);
        Assert.Equal("Você gastou R$ 10,00.", response.Content);
        Assert.Equal(Answer.Id, response.MessageId);
        var block = Assert.Single(response.DisplayBlocks);
        Assert.Equal(3, block.Source!.ItemCount);

        // Assert: ferramenta executada com o usuário do JWT
        await _tools.Received(1).ExecuteAsync(
            "buscar_transacoes", Arg.Is<ToolContext>(c => c.UserId == UserId), Arg.Any<JsonElement>(), Arg.Any<CancellationToken>());

        // Assert: segunda chamada leva a resposta inteira do modelo e o tool_result
        var second = _llm.Requests[1];
        Assert.Equal(3, second.Messages.Count);
        Assert.Contains(second.Messages[1].Content, b => b is LlmThinkingBlock);
        var result = Assert.IsType<LlmToolResultBlock>(Assert.Single(second.Messages[2].Content));
        Assert.Equal("toolu_1", result.ToolUseId);
        Assert.False(result.IsError);

        // Assert: gravação
        var answer = Answer;
        Assert.Equal(AssistantMessageStatus.Ok, answer.Status);
        Assert.Equal(Model, answer.Model);
        Assert.Equal(3, answer.PromptVersion);
        Assert.Equal(2, answer.Iterations);
        Assert.Equal(250, answer.InputTokens);
        Assert.Equal(50, answer.OutputTokens);
        Assert.Equal(1000, answer.CacheCreationInputTokens);
        Assert.Equal(1000, answer.CacheReadInputTokens);
        // (250×1 + 50×5 + 1000×1,25 + 1000×0,1) / 1.000.000
        Assert.Equal(0.00185m, answer.CostUsd);
        Assert.True(answer.LatencyMs >= 0);
        var toolCall = Assert.Single(answer.ToolCalls);
        Assert.Equal("buscar_transacoes", toolCall.Name);
        Assert.Equal("3 lançamentos", toolCall.ResultSummary);
        Assert.Contains("2026-10-01", toolCall.ArgumentsJson);
        Assert.True(toolCall.IsSuccess);
        Assert.Single(answer.DisplayBlocks);

        Assert.Equal(AssistantMessageStatus.Ok, UserMessage.Status);
        await _messages.Received(1).UpdateAsync(Arg.Is<AssistantMessage>(m => m.Role == AssistantMessageRole.User));

        var conversation = Assert.Single(_addedConversations);
        Assert.Equal(UserId, conversation.UserId);
        Assert.Equal("Quanto gastei em outubro?", conversation.Title);
        Assert.Equal(2, conversation.MessageCount);
        Assert.Equal(conversation.Id, answer.ConversationId);
        Assert.Equal(conversation.Id, UserMessage.ConversationId);
    }

    [Fact]
    public async Task AskAsync_ShouldSendActivePromptDateTimezoneToolsAndLimits()
    {
        // Arrange
        _llm.Enqueue(Text("Olá!"));

        // Act
        await AskAsync();

        // Assert
        var request = Assert.Single(_llm.Requests);
        Assert.Equal(Model, request.Model);
        Assert.Equal("Prompt ativo", request.SystemPrompt);
        Assert.Contains("2026-12-01", request.SystemContext);
        Assert.Contains("America/Sao_Paulo", request.SystemContext);
        Assert.Contains(AssistantService.OutOfDomainMarker, request.SystemContext);
        Assert.Equal(1024, request.MaxOutputTokens);
        Assert.Same(SearchDefinition, Assert.Single(request.Tools));
        Assert.Equal("Quanto gastei em outubro?", Assert.IsType<LlmTextBlock>(Assert.Single(Assert.Single(request.Messages).Content)).Text);
    }

    [Fact]
    public async Task AskAsync_WithSeveralToolUses_ShouldRunThemInParallelAndReturnResultsInOrder()
    {
        // Arrange: a primeira ferramenta só termina depois que a segunda começou
        var secondStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _llm.Enqueue(ToolUse(
            ("toolu_a", "buscar_transacoes", new { dataInicio = "2026-09-01" }),
            ("toolu_b", "saldo_contas", new { })));
        _llm.Enqueue(Text("Pronto."));
        _tools.ExecuteAsync("buscar_transacoes", Arg.Any<ToolContext>(), Arg.Any<JsonElement>(), Arg.Any<CancellationToken>())
            .Returns(async _ =>
            {
                await secondStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
                return ToolSuccess("a");
            });
        _tools.ExecuteAsync("saldo_contas", Arg.Any<ToolContext>(), Arg.Any<JsonElement>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                secondStarted.SetResult();
                return Task.FromResult(ToolSuccess("b"));
            });

        // Act
        var response = await AskAsync();

        // Assert
        Assert.Equal("Ok", response.Status);
        var results = _llm.Requests[1].Messages[2].Content.Cast<LlmToolResultBlock>().ToList();
        Assert.Equal(new[] { "toolu_a", "toolu_b" }, results.Select(r => r.ToolUseId));
        Assert.Equal(new[] { "a", "b" }, Answer.ToolCalls.Select(c => c.ResultSummary));
    }

    [Fact]
    public async Task AskAsync_WhenToolReturnsError_ShouldSendIsErrorAndContinue()
    {
        // Arrange
        _llm.Enqueue(ToolUse(("toolu_1", "buscar_transacoes", new { dataInicio = "ontem" })));
        _llm.Enqueue(Text("Não encontrei dados."));
        _tools.ExecuteAsync("buscar_transacoes", Arg.Any<ToolContext>(), Arg.Any<JsonElement>(), Arg.Any<CancellationToken>())
            .Returns(AssistantToolResult.Error(AssistantToolErrorCodes.InvalidArguments, "dataInicio inválida"));

        // Act
        var response = await AskAsync();

        // Assert
        Assert.Equal("Ok", response.Status);
        Assert.Empty(response.DisplayBlocks);
        var result = Assert.IsType<LlmToolResultBlock>(_llm.Requests[1].Messages[2].Content.Single());
        Assert.True(result.IsError);
        var toolCall = Assert.Single(Answer.ToolCalls);
        Assert.False(toolCall.IsSuccess);
        Assert.Equal(AssistantToolErrorCodes.InvalidArguments, toolCall.ErrorCode);
    }

    [Fact]
    public async Task AskAsync_WithOutOfDomainMarker_ShouldStoreRefusedWithoutMarker()
    {
        // Arrange
        _llm.Enqueue(Text($"{AssistantService.OutOfDomainMarker} Só respondo sobre suas finanças no app."));

        // Act
        var response = await AskAsync("Qual a capital da França?");

        // Assert
        Assert.Equal("Refused", response.Status);
        Assert.Equal("Só respondo sobre suas finanças no app.", response.Content);
        Assert.Equal(AssistantMessageStatus.Refused, Answer.Status);
        Assert.Equal(AssistantMessageStatus.Refused, UserMessage.Status);
        Assert.Null(Answer.ErrorCode);
    }

    // --- Limites e falhas ---

    [Fact]
    public async Task AskAsync_WhenModelKeepsCallingTools_ShouldStopAtMaxIterationsWithTimeout()
    {
        // Arrange
        for (var i = 0; i < 10; i++)
            _llm.Enqueue(ToolUse(($"toolu_{i}", "buscar_transacoes", new { })));
        _tools.ExecuteAsync(Arg.Any<string>(), Arg.Any<ToolContext>(), Arg.Any<JsonElement>(), Arg.Any<CancellationToken>())
            .Returns(ToolSuccess());

        // Act
        var response = await AskAsync();

        // Assert
        Assert.Equal(6, _llm.Requests.Count);
        Assert.Equal("Timeout", response.Status);
        Assert.Equal(AssistantService.TimeoutMessage, response.Content);
        Assert.Equal(AssistantService.ErrorCodes.MaxIterations, Answer.ErrorCode);
        Assert.Equal(6, Answer.Iterations);
        Assert.Equal(6, Answer.ToolCalls.Count);
        Assert.Equal(AssistantMessageStatus.Timeout, UserMessage.Status);
    }

    [Fact]
    public async Task AskAsync_WhenTotalTimeExpires_ShouldStopWithTimeout()
    {
        // Arrange
        _options.TimeoutSeconds = 1;
        _llm.Enqueue(async (_, cancellationToken) =>
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return Text("nunca");
        });

        // Act
        var response = await AskAsync();

        // Assert
        Assert.Equal("Timeout", response.Status);
        Assert.Equal(AssistantService.ErrorCodes.Timeout, Answer.ErrorCode);
        Assert.Equal(AssistantMessageStatus.Timeout, UserMessage.Status);
    }

    [Theory]
    [InlineData(LlmStopReason.Refusal, AssistantService.ErrorCodes.ProviderRefusal, AssistantService.ProviderRefusalMessage)]
    [InlineData(LlmStopReason.MaxTokens, AssistantService.ErrorCodes.MaxTokens, AssistantService.TruncatedMessage)]
    [InlineData(LlmStopReason.Other, AssistantService.ErrorCodes.UnexpectedStop, AssistantService.ErrorMessage)]
    public async Task AskAsync_WhenModelStopsAbnormally_ShouldStoreErrorWithCode(LlmStopReason stop, string errorCode, string message)
    {
        // Arrange
        _llm.Enqueue(Text("texto parcial", stop, new AssistantTokenUsage(10, 1024, 0, 0)));

        // Act
        var response = await AskAsync();

        // Assert
        Assert.Equal("Error", response.Status);
        Assert.Equal(message, response.Content);
        Assert.Equal(errorCode, Answer.ErrorCode);
        Assert.Equal(1024, Answer.OutputTokens);
        Assert.Equal(AssistantMessageStatus.Error, UserMessage.Status);
    }

    [Fact]
    public async Task AskAsync_WhenProviderFailsAfterRetries_ShouldStoreErrorWithProviderCode()
    {
        // Arrange
        _llm.Enqueue((_, _) => throw new LlmException(LlmErrorCodes.Unavailable, "falha"));

        // Act
        var response = await AskAsync();

        // Assert
        Assert.Equal("Error", response.Status);
        Assert.Equal(AssistantService.ErrorMessage, response.Content);
        Assert.Equal(LlmErrorCodes.Unavailable, Answer.ErrorCode);
        Assert.Equal(AssistantMessageStatus.Error, UserMessage.Status);
        Assert.Equal(LlmErrorCodes.Unavailable, UserMessage.ErrorCode);
    }

    [Fact]
    public async Task AskAsync_WhenUnexpectedErrorHappens_ShouldStoreInternalError()
    {
        // Arrange
        _llm.Enqueue(ToolUse(("toolu_1", "buscar_transacoes", new { })));
        _tools.ExecuteAsync(Arg.Any<string>(), Arg.Any<ToolContext>(), Arg.Any<JsonElement>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("bug"));

        // Act
        var response = await AskAsync();

        // Assert
        Assert.Equal("Error", response.Status);
        Assert.Equal(AssistantService.ErrorCodes.InternalError, Answer.ErrorCode);
    }

    [Fact]
    public async Task AskAsync_WhenClientCancels_ShouldReleaseQuestionAndRethrow()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        _llm.Enqueue(async (_, cancellationToken) =>
        {
            await cancellation.CancelAsync();
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return Text("nunca");
        });

        // Act & Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => AskAsync(cancellationToken: cancellation.Token));
        Assert.Equal(AssistantMessageStatus.Error, UserMessage.Status);
        Assert.Equal(AssistantService.ErrorCodes.ClientCancelled, Answer.ErrorCode);
    }

    // --- Histórico ---

    [Fact]
    public async Task AskAsync_InExistingConversation_ShouldSendOnlyRecentCompletedTextHistory()
    {
        // Arrange
        _conversations.GetByIdAsync(ConversationId).Returns(new AssistantConversation
        {
            Id = ConversationId, UserId = UserId, Title = "Antiga", MessageCount = 8
        });
        var start = new DateTime(2026, 11, 1);
        var history = new List<AssistantMessage>
        {
            Message(AssistantMessageRole.User, "p1", AssistantMessageStatus.Ok, start),
            Message(AssistantMessageRole.Assistant, "r1", AssistantMessageStatus.Ok, start.AddMinutes(1)),
            Message(AssistantMessageRole.User, "p2", AssistantMessageStatus.Error, start.AddMinutes(2)),
            Message(AssistantMessageRole.Assistant, "erro amigável", AssistantMessageStatus.Error, start.AddMinutes(3)),
            Message(AssistantMessageRole.User, "p3", AssistantMessageStatus.Ok, start.AddMinutes(4)),
            Message(AssistantMessageRole.Assistant, "r3", AssistantMessageStatus.Ok, start.AddMinutes(5)),
            Message(AssistantMessageRole.User, "p4", AssistantMessageStatus.Refused, start.AddMinutes(6)),
            Message(AssistantMessageRole.Assistant, "r4", AssistantMessageStatus.Refused, start.AddMinutes(7))
        };
        _messages.GetRecentByConversationAsync(UserId, ConversationId, 8).Returns(history);
        _llm.Enqueue(Text("r5"));

        // Act
        var response = await AskAsync("p5", ConversationId);

        // Assert: 4 mensagens de histórico (sem as de erro) + a pergunta nova
        var texts = _llm.Requests.Single().Messages
            .Select(m => $"{m.Role}:{((LlmTextBlock)m.Content.Single()).Text}")
            .ToList();
        Assert.Equal(new[] { "User:p3", "Assistant:r3", "User:p4", "Assistant:r4", "User:p5" }, texts);
        Assert.Equal(ConversationId, response.ConversationId);
        Assert.Empty(_addedConversations);
        await _conversations.Received(1).UpdateAsync(Arg.Is<AssistantConversation>(c => c.MessageCount == 10 && c.Title == "Antiga"));
    }

    private static AssistantMessage Message(AssistantMessageRole role, string content, AssistantMessageStatus status, DateTime createdAt)
        => new() { ConversationId = ConversationId, UserId = UserId, Role = role, Content = content, Status = status, CreatedAt = createdAt };

    [Fact]
    public async Task AskAsync_WithLongQuestion_ShouldCutTitleAtSixtyCharacters()
    {
        // Arrange
        _llm.Enqueue(Text("ok"));
        var question = "Quanto   gastei\ncom " + new string('x', 100);

        // Act
        await AskAsync(question);

        // Assert
        var title = Assert.Single(_addedConversations).Title;
        Assert.Equal(AssistantService.MaxTitleLength, title.Length);
        Assert.StartsWith("Quanto gastei com x", title);
    }

    // --- Acesso ---

    [Fact]
    public async Task AskAsync_WithoutPremium_ShouldThrowBeforePersistingOrCallingModel()
    {
        // Arrange
        _subscriptions.EnsurePremiumAccessAsync(UserId).ThrowsAsync(new PremiumRequiredException());

        // Act & Assert
        await Assert.ThrowsAsync<PremiumRequiredException>(() => AskAsync());
        Assert.Empty(_addedMessages);
        Assert.Empty(_llm.Requests);
        await _access.DidNotReceiveWithAnyArgs().EnsureCanAskAsync(default!, default!);
    }

    [Fact]
    public async Task AskAsync_WhenDisabled_ShouldThrowUnavailable()
    {
        // Arrange
        _settings.GetAsync().Returns(new AssistantSettings { Enabled = false, Model = Model });

        // Act & Assert
        await Assert.ThrowsAsync<AssistantUnavailableException>(() => AskAsync());
        Assert.Empty(_addedMessages);
        Assert.Empty(_llm.Requests);
        // Desligado vem antes da cota: quem esbarra no 503 não gasta consulta de cota
        await _access.DidNotReceiveWithAnyArgs().EnsureCanAskAsync(default!, default!);
    }

    [Fact]
    public async Task AskAsync_WhenSettingsMissingProviderNotConfiguredOrNoActivePrompt_ShouldThrowUnavailable()
    {
        // Settings ausentes
        _settings.GetAsync().Returns((AssistantSettings?)null);
        await Assert.ThrowsAsync<AssistantUnavailableException>(() => AskAsync());

        // Provedor sem chave
        _settings.GetAsync().Returns(new AssistantSettings { Enabled = true, Model = Model });
        _llm.IsConfigured = false;
        await Assert.ThrowsAsync<AssistantUnavailableException>(() => AskAsync());

        // Sem prompt ativo
        _llm.IsConfigured = true;
        _prompts.GetActiveAsync().Returns((AssistantPrompt?)null);
        await Assert.ThrowsAsync<AssistantUnavailableException>(() => AskAsync());

        Assert.Empty(_addedMessages);
    }

    [Fact]
    public async Task AskAsync_ShouldCheckAccessLimitsWithCurrentSettingsBeforePersisting()
    {
        // Arrange
        var settings = new AssistantSettings { Enabled = true, Model = Model, DailyQuota = 7 };
        _settings.GetAsync().Returns(settings);
        var persistedBeforeCheck = true;
        _access.EnsureCanAskAsync(UserId, settings).Returns(_ =>
        {
            persistedBeforeCheck = _addedMessages.Count > 0;
            return Task.CompletedTask;
        });
        _llm.Enqueue(Text("ok"));

        // Act
        await AskAsync();

        // Assert
        await _access.Received(1).EnsureCanAskAsync(UserId, settings);
        Assert.False(persistedBeforeCheck);
    }

    public static TheoryData<Exception> AccessDeniedExceptions => new()
    {
        new AssistantCostCapReachedException(),
        new AssistantConsentRequiredException(),
        new AssistantQuotaExceededException(5, new DateTime(2026, 12, 2, 3, 0, 0, DateTimeKind.Utc), "Cota esgotada")
    };

    [Theory]
    [MemberData(nameof(AccessDeniedExceptions))]
    public async Task AskAsync_WhenAccessLimitRefuses_ShouldThrowBeforePersistingOrCallingModel(Exception refusal)
    {
        // Arrange
        _access.EnsureCanAskAsync(UserId, Arg.Any<AssistantSettings>()).ThrowsAsync(refusal);

        // Act
        var thrown = await Assert.ThrowsAnyAsync<Exception>(() => AskAsync());

        // Assert
        Assert.Same(refusal, thrown);
        Assert.Empty(_addedMessages);
        Assert.Empty(_llm.Requests);
        await _conversations.DidNotReceiveWithAnyArgs().AddAsync(default!);
    }

    [Fact]
    public async Task AskAsync_WhenAnotherQuestionIsInProgress_ShouldThrowConflictWithoutCallingModel()
    {
        // Arrange: o índice único parcial recusa a inserção da pergunta em Processing
        _messages.AddAsync(Arg.Is<AssistantMessage>(m => m.Role == AssistantMessageRole.User))
            .ThrowsAsync(new AssistantQuestionInProgressException());

        // Act & Assert
        await Assert.ThrowsAsync<AssistantQuestionInProgressException>(() => AskAsync());
        Assert.Empty(_llm.Requests);
        await _conversations.DidNotReceiveWithAnyArgs().AddAsync(default!);
        await _messages.DidNotReceiveWithAnyArgs().UpdateAsync(default!);
    }

    [Theory]
    [InlineData("id-invalido")]
    [InlineData(ConversationId)]
    public async Task AskAsync_WithUnknownOrForeignConversation_ShouldThrowNotFound(string conversationId)
    {
        // Arrange: a conversa existe, mas é de outro usuário
        _conversations.GetByIdAsync(ConversationId).Returns(new AssistantConversation { Id = ConversationId, UserId = "outro" });

        // Act & Assert
        await Assert.ThrowsAsync<KeyNotFoundException>(() => AskAsync(conversationId: conversationId));
        Assert.Empty(_addedMessages);
    }

    [Fact]
    public async Task AskAsync_ShouldStoreQuestionAsProcessingBeforeCallingModel()
    {
        // Arrange
        AssistantMessageStatus? statusDuringCall = null;
        _llm.Enqueue((_, _) =>
        {
            statusDuringCall = UserMessage.Status;
            return Task.FromResult(Text("ok"));
        });

        // Act
        await AskAsync();

        // Assert
        Assert.Equal(AssistantMessageStatus.Processing, statusDuringCall);
        Assert.Equal(AssistantMessageStatus.Ok, UserMessage.Status);
    }

    /// <summary>Modelo simulado: devolve as respostas na ordem e guarda cópia de cada requisição.</summary>
    private sealed class FakeLlmClient : ILlmClient
    {
        private readonly Queue<Func<LlmRequest, CancellationToken, Task<LlmResponse>>> _responses = new();

        public bool IsConfigured { get; set; } = true;

        public List<LlmRequest> Requests { get; } = [];

        public void Enqueue(LlmResponse response) => _responses.Enqueue((_, _) => Task.FromResult(response));

        public void Enqueue(Func<LlmRequest, CancellationToken, Task<LlmResponse>> response) => _responses.Enqueue(response);

        public Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken cancellationToken)
        {
            // O loop reaproveita a lista de mensagens; a cópia preserva o que foi enviado em cada volta
            Requests.Add(request with { Messages = request.Messages.ToList() });
            return _responses.Dequeue()(request, cancellationToken);
        }
    }
}
