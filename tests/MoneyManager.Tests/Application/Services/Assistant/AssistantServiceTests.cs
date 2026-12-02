using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.DTOs.Response;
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
    private readonly RecordingWriter _writer = new();
    private readonly List<AssistantMessage> _addedMessages = [];
    private readonly List<AssistantConversation> _addedConversations = [];

    private readonly AssistantOptions _options = new()
    {
        MaxIterations = 6,
        TimeoutSeconds = 30,
        HistoryMessages = 4,
        MaxOutputTokens = 5000,
        MaxRecategorizationsPerAnswer = 7,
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
        _tools.GetStatusLabel(Arg.Any<string>(), Arg.Any<JsonElement>()).Returns(call => $"Executando {call.Arg<string>()}...");
        _access.GetRemainingQuotaAsync(UserId, Arg.Any<AssistantSettings>()).Returns(3);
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

    private async Task<AskResult> AskAsync(
        string question = "Quanto gastei em outubro?",
        string? conversationId = null,
        CancellationToken cancellationToken = default)
    {
        await CreateService().AskAsync(UserId, conversationId, new AssistantAskRequestDto { Question = question }, _writer, cancellationToken);
        return new AskResult(_writer.Events);
    }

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
        // Conversa nova: sem o aviso de histórico
        Assert.DoesNotContain("aparecem só com o texto final", request.SystemContext);
        Assert.Equal(5000, request.MaxOutputTokens);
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
        // Com histórico só de texto, o contexto avisa que as consultas anteriores foram feitas
        Assert.Contains("aparecem só com o texto final", _llm.Requests.Single().SystemContext);
        Assert.Equal(ConversationId, response.ConversationId);
        Assert.Empty(_addedConversations);
        // Conversa existente: só a contagem e a data mudam, sem substituir o documento (título e exclusão preservados)
        await _conversations.Received(1).RecordMessagesAsync(ConversationId, 2, Answer.CreatedAt);
        await _conversations.DidNotReceiveWithAnyArgs().UpdateAsync(default!);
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
        Assert.False(_writer.Opened);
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
        Assert.False(_writer.Opened);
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
        Assert.False(_writer.Opened);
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
        Assert.False(_writer.Opened);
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
        Assert.False(_writer.Opened);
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

    // --- Streaming ---

    [Fact]
    public async Task AskAsync_ShouldOpenStreamAfterPersistingQuestionAndEndWithDone()
    {
        // Arrange
        var questionsAtOpen = -1;
        _llm.Enqueue(ToolUse(("toolu_1", "buscar_transacoes", new { dataInicio = "2026-10-01" })));
        _llm.Enqueue(Text("Você gastou R$ 10,00.", usage: new AssistantTokenUsage(150, 30, 0, 1000)));
        _tools.ExecuteAsync("buscar_transacoes", Arg.Any<ToolContext>(), Arg.Any<JsonElement>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                questionsAtOpen = _addedMessages.Count;
                return Task.FromResult(ToolSuccess());
            });

        // Act
        var result = await AskAsync();

        // Assert: tool_start, tool_end, text_delta e done por último
        Assert.Equal(0, _writer.EventsBeforeOpen);
        Assert.Equal(1, questionsAtOpen);
        Assert.Collection(result.Events,
            e =>
            {
                var start = Assert.IsType<AssistantToolStartEvent>(e);
                Assert.Equal("toolu_1", start.ToolUseId);
                Assert.Equal("Executando buscar_transacoes...", start.Label);
            },
            e =>
            {
                var end = Assert.IsType<AssistantToolEndEvent>(e);
                Assert.Equal("toolu_1", end.ToolUseId);
                Assert.True(end.IsSuccess);
                Assert.Equal(3, end.Display!.Source!.ItemCount);
            },
            e => Assert.Equal("Você gastou R$ 10,00.", Assert.IsType<AssistantTextDeltaEvent>(e).Text),
            e =>
            {
                var done = Assert.IsType<AssistantDoneEvent>(e);
                Assert.Equal(Answer.Id, done.MessageId);
                Assert.Equal(Answer.ConversationId, done.ConversationId);
                Assert.Equal("Ok", done.Status);
                Assert.Equal(3, done.RemainingQuota);
                Assert.Equal(Answer.CostUsd, done.CostUsd);
            });
    }

    [Fact]
    public async Task AskAsync_WithParallelTools_ShouldPairEveryStartWithItsEnd()
    {
        // Arrange
        _llm.Enqueue(ToolUse(("toolu_a", "buscar_transacoes", new { }), ("toolu_b", "saldo_contas", new { })));
        _llm.Enqueue(Text("Pronto."));
        _tools.ExecuteAsync(Arg.Any<string>(), Arg.Any<ToolContext>(), Arg.Any<JsonElement>(), Arg.Any<CancellationToken>())
            .Returns(ToolSuccess());

        // Act
        var result = await AskAsync();

        // Assert
        var toolEvents = result.Events
            .Select(e => e switch
            {
                AssistantToolStartEvent start => $"start:{start.ToolUseId}",
                AssistantToolEndEvent end => $"end:{end.ToolUseId}",
                _ => null
            })
            .OfType<string>()
            .ToList();
        Assert.Equal(["start:toolu_a", "start:toolu_b", "end:toolu_a", "end:toolu_b"], toolEvents);
        Assert.IsType<AssistantDoneEvent>(result.Events[^1]);
    }

    [Fact]
    public async Task AskAsync_ShouldStoreExactlyTheConcatenationOfTextDeltas()
    {
        // Arrange: espaços nas pontas e trechos só com espaço
        _llm.EnqueueChunks(LlmStopReason.EndTurn, "  ", "Você ", "gastou", " ", "R$ 10,00.", "  \n");

        // Act
        var result = await AskAsync();

        // Assert
        Assert.Equal("Você gastou R$ 10,00.", result.Text);
        Assert.Equal(result.Text, Answer.Content);
        Assert.DoesNotContain(result.Events.OfType<AssistantTextDeltaEvent>(), e => e.Text.Length == 0);
    }

    [Fact]
    public async Task AskAsync_WithRefusalMarkerSplitAcrossChunks_ShouldNeverSendTheMarker()
    {
        // Arrange
        _llm.EnqueueChunks(LlmStopReason.EndTurn, "[FORA_", "DO_DOMI", "NIO] Só respondo", " sobre suas finanças.");

        // Act
        var result = await AskAsync("Qual a capital da França?");

        // Assert
        Assert.Equal("Refused", result.Done!.Status);
        Assert.Equal("Só respondo sobre suas finanças.", result.Text);
        Assert.Equal(result.Text, Answer.Content);
        Assert.DoesNotContain(result.Events.OfType<AssistantTextDeltaEvent>(), e => e.Text.Contains('['));
        Assert.Equal(AssistantMessageStatus.Refused, Answer.Status);
    }

    [Fact]
    public async Task AskAsync_WhenStartLooksLikeMarkerButIsNot_ShouldSendItAsText()
    {
        // Arrange
        _llm.EnqueueChunks(LlmStopReason.EndTurn, "[FO", "O] é o código da sua categoria.");

        // Act
        var result = await AskAsync();

        // Assert
        Assert.Equal("Ok", result.Status);
        Assert.Equal("[FOO] é o código da sua categoria.", result.Text);
        Assert.Equal(result.Text, Answer.Content);
    }

    [Fact]
    public async Task AskAsync_WithTextBeforeToolUse_ShouldSeparateTurnsAndStoreTheSameText()
    {
        // Arrange
        _llm.EnqueueStream(async (_, onText, cancellationToken) =>
        {
            await onText("Vou consultar suas transações. ", cancellationToken);
            return ToolUse(("toolu_1", "buscar_transacoes", new { }));
        });
        _llm.EnqueueChunks(LlmStopReason.EndTurn, "Você gastou ", "R$ 10,00.");
        _tools.ExecuteAsync(Arg.Any<string>(), Arg.Any<ToolContext>(), Arg.Any<JsonElement>(), Arg.Any<CancellationToken>())
            .Returns(ToolSuccess());

        // Act
        var result = await AskAsync();

        // Assert
        Assert.Equal("Vou consultar suas transações.\n\nVocê gastou R$ 10,00.", result.Text);
        Assert.Equal(result.Text, Answer.Content);
    }

    [Fact]
    public async Task AskAsync_WhenProviderFailsAfterText_ShouldEndWithErrorEventAndFriendlyMessage()
    {
        // Arrange: o streaming cai depois do primeiro trecho
        _llm.EnqueueStream(async (_, onText, cancellationToken) =>
        {
            await onText("Você gastou", cancellationToken);
            throw new LlmException(LlmErrorCodes.Unavailable, "conexão interrompida");
        });

        // Act
        var result = await AskAsync();

        // Assert
        Assert.IsType<AssistantTextDeltaEvent>(result.Events[0]);
        var error = Assert.IsType<AssistantErrorEvent>(result.Events[^1]);
        Assert.Null(result.Done);
        Assert.Equal("Error", error.Status);
        Assert.Equal(LlmErrorCodes.Unavailable, error.ErrorCode);
        Assert.Equal(AssistantService.ErrorMessage, error.Message);
        Assert.Equal(Answer.Id, error.MessageId);
        Assert.Equal(AssistantService.ErrorMessage, Answer.Content);
        Assert.Equal(AssistantMessageStatus.Error, UserMessage.Status);
        await _access.DidNotReceiveWithAnyArgs().GetRemainingQuotaAsync(default!, default!);
    }

    [Fact]
    public async Task AskAsync_WhenClientCancels_ShouldNotSendFinalEvent()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        _llm.EnqueueStream(async (_, onText, cancellationToken) =>
        {
            await onText("Começo", cancellationToken);
            await cancellation.CancelAsync();
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return Text("nunca");
        });

        // Act & Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => AskAsync(cancellationToken: cancellation.Token));
        Assert.DoesNotContain(_writer.Events, e => e is AssistantDoneEvent or AssistantErrorEvent);
        Assert.Equal(AssistantMessageStatus.Error, UserMessage.Status);
    }

    [Fact]
    public async Task AskAsync_WhenWritingToDisconnectedClientFails_ShouldReleaseQuestion()
    {
        // Arrange: o cliente saiu; escrever falha com erro de E/S e o pedido é cancelado
        using var cancellation = new CancellationTokenSource();
        _writer.OnWrite = async _ =>
        {
            await cancellation.CancelAsync();
            throw new IOException("conexão fechada");
        };
        _llm.Enqueue(Text("Olá"));

        // Act & Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => AskAsync(cancellationToken: cancellation.Token));
        Assert.Equal(AssistantMessageStatus.Error, UserMessage.Status);
        Assert.Equal(AssistantService.ErrorCodes.ClientCancelled, Answer.ErrorCode);
    }

    [Fact]
    public async Task AskAsync_WithMoreThanMaxDisplayBlocks_ShouldSendOnlyStoredTables()
    {
        // Arrange: seis ferramentas com tabela na mesma volta; só cinco são gravadas
        _llm.Enqueue(ToolUse(Enumerable.Range(1, 6).Select(i => ($"toolu_{i}", "buscar_transacoes", (object)new { })).ToArray()));
        _llm.Enqueue(Text("Pronto."));
        _tools.ExecuteAsync(Arg.Any<string>(), Arg.Any<ToolContext>(), Arg.Any<JsonElement>(), Arg.Any<CancellationToken>())
            .Returns(_ => ToolSuccess());

        // Act
        var result = await AskAsync();

        // Assert
        var ends = result.Events.OfType<AssistantToolEndEvent>().ToList();
        Assert.Equal(6, ends.Count);
        Assert.Equal(AssistantService.MaxDisplayBlocks, ends.Count(e => e.Display is not null));
        Assert.Equal(AssistantService.MaxDisplayBlocks, Answer.DisplayBlocks.Count);
    }

    [Fact]
    public async Task AskAsync_WhenToolProposesChange_ShouldSendPendingActionAfterToolEndAndStoreProposal()
    {
        // Arrange
        var now = AssistantToolScenario.Time.GetUtcNow().UtcDateTime;
        ToolContext? receivedContext = null;
        var action = new AssistantPendingAction
        {
            UserId = UserId,
            Payload = new AssistantRecategorizationPayload
            {
                Source = AssistantTransactionSource.Card,
                TransactionId = "64b7f0c2a1b2c3d4e5f60799",
                Description = "UBER *TRIP",
                Amount = 27.40m,
                FromCategoryName = "Transporte",
                ToCategoryId = "64b7f0c2a1b2c3d4e5f60798",
                ToCategoryName = "Trabalho"
            },
            ExpiresAt = now.AddMinutes(10)
        };
        _llm.Enqueue(ToolUse(("toolu_1", "propor_recategorizacao", new { transacaoId = "x", novaCategoriaId = "y" })));
        _llm.Enqueue(Text("Preparei a mudança; confirme no cartão."));
        _tools.ExecuteAsync("propor_recategorizacao", Arg.Do<ToolContext>(context => receivedContext = context), Arg.Any<JsonElement>(), Arg.Any<CancellationToken>())
            .Returns(new AssistantToolResult { ModelContent = "{}", Summary = "proposta", PendingAction = action });

        // Act
        var result = await AskAsync();

        // Assert: a ferramenta recebe a conversa e a resposta a que a proposta pertence
        Assert.NotNull(receivedContext);
        Assert.Equal(UserId, receivedContext!.UserId);
        Assert.Equal(result.ConversationId, receivedContext.ConversationId);
        Assert.Equal(result.MessageId, receivedContext.MessageId);

        // Assert: o cartão vem logo depois do tool_end da ferramenta
        var types = result.Events.Select(e => e.EventName).ToList();
        Assert.Equal(types.IndexOf(AssistantToolEndEvent.Name) + 1, types.IndexOf(AssistantPendingActionEvent.Name));
        var pending = Assert.Single(result.Events.OfType<AssistantPendingActionEvent>());
        Assert.Equal("toolu_1", pending.ToolUseId);
        Assert.Equal(action.Id, pending.Action.Id);
        Assert.Equal("Pending", pending.Action.Status);
        Assert.Equal("Transporte", pending.Action.FromCategoryName);
        Assert.Equal("Trabalho", pending.Action.ToCategoryName);
        Assert.Empty(pending.Action.Items);

        // Assert: a resposta guarda a cópia do cartão para reabrir a conversa igual
        var proposal = Assert.Single(Answer.ActionProposals);
        Assert.Equal(action.Id, proposal.ActionId);
        Assert.Equal(action.ExpiresAt, proposal.ExpiresAt);
        Assert.Equal("UBER *TRIP", proposal.Payload.Description);
        Assert.Equal("Ok", result.Status);
    }

    [Fact]
    public async Task AskAsync_WhenToolProposesBatch_ShouldSendItemsInPendingActionAndStoreThemInTheCopy()
    {
        // Arrange
        var now = AssistantToolScenario.Time.GetUtcNow().UtcDateTime;
        var action = new AssistantPendingAction
        {
            UserId = UserId,
            Type = AssistantPendingActionType.RecategorizeBatch,
            Items =
            [
                new AssistantRecategorizationItem
                {
                    Payload = new AssistantRecategorizationPayload
                    {
                        Source = AssistantTransactionSource.Account,
                        TransactionId = "64b7f0c2a1b2c3d4e5f60799",
                        Description = "UBER *TRIP",
                        FromCategoryName = "Sem categoria",
                        ToCategoryName = "Transporte"
                    }
                },
                new AssistantRecategorizationItem
                {
                    Payload = new AssistantRecategorizationPayload
                    {
                        Source = AssistantTransactionSource.Card,
                        TransactionId = "64b7f0c2a1b2c3d4e5f60798",
                        Description = "Geladeira",
                        Installments = 3,
                        FromCategoryName = "Sem categoria",
                        ToCategoryName = "Casa"
                    }
                }
            ],
            ExpiresAt = now.AddMinutes(10)
        };
        _llm.Enqueue(ToolUse(("toolu_1", "propor_recategorizacoes", new { grupos = Array.Empty<object>() })));
        _llm.Enqueue(Text("Preparei as mudanças; confirme no cartão."));
        _tools.ExecuteAsync("propor_recategorizacoes", Arg.Any<ToolContext>(), Arg.Any<JsonElement>(), Arg.Any<CancellationToken>())
            .Returns(new AssistantToolResult { ModelContent = "{}", Summary = "lote", PendingAction = action });

        // Act
        var result = await AskAsync();

        // Assert: o evento leva o lote com os itens
        var pending = Assert.Single(result.Events.OfType<AssistantPendingActionEvent>());
        Assert.Equal("RecategorizeBatch", pending.Action.Type);
        Assert.Equal(["UBER *TRIP", "Geladeira"], pending.Action.Items.Select(item => item.Description));
        Assert.Equal("Card", pending.Action.Items[1].Source);
        Assert.Equal(3, pending.Action.Items[1].Installments);
        Assert.All(pending.Action.Items, item => Assert.Equal("Pending", item.Status));

        // Assert: a cópia na resposta guarda os itens para reabrir a conversa
        var proposal = Assert.Single(Answer.ActionProposals);
        Assert.Equal(AssistantPendingActionType.RecategorizeBatch, proposal.Type);
        Assert.Equal(2, proposal.Items.Count);
    }

    [Fact]
    public async Task AskAsync_ShouldShareOneProposalBudgetPerQuestionWithConfiguredLimit()
    {
        // Arrange: duas propostas na mesma volta e uma terceira na pergunta seguinte
        var contexts = new List<ToolContext>();
        _llm.Enqueue(ToolUse(
            ("toolu_1", "propor_recategorizacao", new { transacaoId = "a", novaCategoriaId = "c" }),
            ("toolu_2", "propor_recategorizacao", new { transacaoId = "b", novaCategoriaId = "c" })));
        _llm.Enqueue(Text("Preparei as mudanças."));
        _llm.Enqueue(ToolUse(("toolu_3", "propor_recategorizacao", new { transacaoId = "d", novaCategoriaId = "c" })));
        _llm.Enqueue(Text("Preparei a mudança."));
        _tools.ExecuteAsync("propor_recategorizacao", Arg.Do<ToolContext>(context => { lock (contexts) contexts.Add(context); }), Arg.Any<JsonElement>(), Arg.Any<CancellationToken>())
            .Returns(AssistantToolResult.Error(AssistantToolErrorCodes.NotFound, "A transação não foi encontrada."));

        // Act
        await AskAsync();
        await AskAsync("E a outra?");

        // Assert: o teto vem da configuração e é o mesmo para as chamadas de uma pergunta
        Assert.Equal(3, contexts.Count);
        Assert.All(contexts, context => Assert.Equal(7, context.ProposalBudget!.Limit));
        Assert.Same(contexts[0].ProposalBudget, contexts[1].ProposalBudget);

        // Assert: cada pergunta começa com um teto novo
        Assert.NotSame(contexts[0].ProposalBudget, contexts[2].ProposalBudget);
        Assert.Equal(0, contexts[2].ProposalBudget!.Used);
    }

    [Fact]
    public async Task AskAsync_WhenToolReturnsErrorWithoutProposal_ShouldNotSendPendingAction()
    {
        // Arrange
        _llm.Enqueue(ToolUse(("toolu_1", "propor_recategorizacao", new { transacaoId = "x", novaCategoriaId = "y" })));
        _llm.Enqueue(Text("Não encontrei a transação."));
        _tools.ExecuteAsync("propor_recategorizacao", Arg.Any<ToolContext>(), Arg.Any<JsonElement>(), Arg.Any<CancellationToken>())
            .Returns(AssistantToolResult.Error(AssistantToolErrorCodes.NotFound, "A transação não foi encontrada."));

        // Act
        var result = await AskAsync();

        // Assert
        Assert.Empty(result.Events.OfType<AssistantPendingActionEvent>());
        Assert.Empty(Answer.ActionProposals);
    }

    /// <summary>
    /// Modelo simulado: devolve as respostas na ordem, envia o texto de cada uma como trecho de
    /// streaming e guarda cópia de cada requisição.
    /// </summary>
    private sealed class FakeLlmClient : ILlmClient
    {
        private readonly Queue<Func<LlmRequest, Func<string, CancellationToken, Task>, CancellationToken, Task<LlmResponse>>> _responses = new();

        public bool IsConfigured { get; set; } = true;

        public List<LlmRequest> Requests { get; } = [];

        public void Enqueue(LlmResponse response) => Enqueue((_, _) => Task.FromResult(response));

        /// <summary>Resposta calculada na hora; o texto dela é enviado depois, num trecho por bloco.</summary>
        public void Enqueue(Func<LlmRequest, CancellationToken, Task<LlmResponse>> response)
            => _responses.Enqueue(async (request, onText, cancellationToken) =>
            {
                var result = await response(request, cancellationToken);
                foreach (var block in result.Content.OfType<LlmTextBlock>())
                    await onText(block.Text, cancellationToken);
                return result;
            });

        /// <summary>Resposta que controla o streaming (trechos, falha no meio).</summary>
        public void EnqueueStream(Func<LlmRequest, Func<string, CancellationToken, Task>, CancellationToken, Task<LlmResponse>> response)
            => _responses.Enqueue(response);

        /// <summary>Envia os trechos na ordem e termina com o texto completo e o motivo de parada.</summary>
        public void EnqueueChunks(LlmStopReason stop, params string[] chunks)
            => EnqueueStream(async (_, onText, cancellationToken) =>
            {
                foreach (var chunk in chunks)
                    await onText(chunk, cancellationToken);
                return Text(string.Concat(chunks), stop);
            });

        public Task<LlmResponse> StreamAsync(
            LlmRequest request,
            Func<string, CancellationToken, Task> onTextDelta,
            CancellationToken cancellationToken)
        {
            // O loop reaproveita a lista de mensagens; a cópia preserva o que foi enviado em cada volta
            Requests.Add(request with { Messages = request.Messages.ToList() });
            return _responses.Dequeue()(request, onTextDelta, cancellationToken);
        }
    }

    /// <summary>Escritor de eventos em memória; registra quando o stream foi aberto.</summary>
    private sealed class RecordingWriter : IAssistantEventWriter
    {
        public List<AssistantStreamEvent> Events { get; } = [];

        public bool Opened { get; private set; }

        public int EventsBeforeOpen { get; private set; } = -1;

        public Func<AssistantStreamEvent, Task>? OnWrite { get; set; }

        public Task OpenAsync(CancellationToken cancellationToken)
        {
            Opened = true;
            EventsBeforeOpen = Events.Count;
            return Task.CompletedTask;
        }

        public async Task WriteAsync(AssistantStreamEvent streamEvent, CancellationToken cancellationToken)
        {
            Assert.True(Opened, "evento enviado antes de abrir o stream");
            Events.Add(streamEvent);
            if (OnWrite is not null)
                await OnWrite(streamEvent);
        }
    }

    /// <summary>Visão da resposta montada a partir dos eventos, como o cliente a veria.</summary>
    private sealed class AskResult(IReadOnlyList<AssistantStreamEvent> events)
    {
        public IReadOnlyList<AssistantStreamEvent> Events { get; } = events.ToList();
        public AssistantDoneEvent? Done => Events.OfType<AssistantDoneEvent>().SingleOrDefault();
        public AssistantErrorEvent? Error => Events.OfType<AssistantErrorEvent>().SingleOrDefault();
        public string Text => string.Concat(Events.OfType<AssistantTextDeltaEvent>().Select(e => e.Text));
        public string Status => Done?.Status ?? Error!.Status;
        public string Content => Done is not null ? Text : Error!.Message;
        public string ConversationId => Done?.ConversationId ?? Error!.ConversationId!;
        public string MessageId => Done?.MessageId ?? Error!.MessageId!;
        public List<AssistantDisplayBlockDto> DisplayBlocks
            => Events.OfType<AssistantToolEndEvent>().Where(e => e.Display is not null).Select(e => e.Display!).ToList();
    }
}
