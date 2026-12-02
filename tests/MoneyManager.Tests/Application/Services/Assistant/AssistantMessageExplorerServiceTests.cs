using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.Services.Assistant;
using MoneyManager.Application.Validators;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Interfaces;
using NSubstitute;
using Xunit;

namespace MoneyManager.Tests.Application.Services.Assistant;

public class AssistantMessageExplorerServiceTests
{
    private const string UserA = "6740e7a10000000000000001";
    private const string UserGone = "6740e7a10000000000000002";
    private const string AnswerId = "6740e7a10000000000000010";

    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly IAssistantMessageRepository _messages = Substitute.For<IAssistantMessageRepository>();
    private readonly IUserRepository _users = Substitute.For<IUserRepository>();

    public AssistantMessageExplorerServiceTests()
    {
        _unitOfWork.AssistantMessages.Returns(_messages);
        _unitOfWork.Users.Returns(_users);
        _users.GetByIdAsync(UserA).Returns(new User { Id = UserA, Email = "luana@gmail.com" });
        _messages.GetAnswersForAdminAsync(Arg.Any<AssistantAnswerAdminFilter>(), Arg.Any<int>(), Arg.Any<int>())
            .Returns((new List<AssistantMessage>(), 0L));
    }

    private AssistantMessageExplorerService CreateService() => new(_unitOfWork);

    private static AssistantMessage Answer(string userId = UserA) => new()
    {
        Id = AnswerId,
        ConversationId = "conv-1",
        UserId = userId,
        Role = AssistantMessageRole.Assistant,
        Content = "Você gastou R$ 120,00 com iFood.",
        Status = AssistantMessageStatus.Ok,
        Model = "claude-haiku-5-5",
        PromptVersion = 2,
        InputTokens = 100,
        OutputTokens = 50,
        CacheReadInputTokens = 900,
        CacheCreationInputTokens = 10,
        CostUsd = 0.0004m,
        LatencyMs = 1800,
        Iterations = 2,
        CreatedAt = new DateTime(2026, 11, 30, 15, 0, 5, DateTimeKind.Utc),
        ToolCalls =
        [
            new AssistantToolCall { Name = "buscar_transacoes", ArgumentsJson = "{\"texto\":\"ifood\"}", ResultSummary = "4 lançamentos", IsSuccess = true, DurationMs = 40 },
            new AssistantToolCall { Name = "buscar_transacoes", ArgumentsJson = "{}", ResultSummary = "", IsSuccess = false, ErrorCode = "invalid_arguments", DurationMs = 3 }
        ],
        Feedback = new AssistantFeedback { Rating = AssistantFeedbackRating.Down, Reason = "wrong", Comment = "Faltou um pedido" }
    };

    [Fact]
    public async Task GetMessagesAsync_ShouldCombineEveryFilterAndPageInBrasiliaDates()
    {
        // Arrange
        var request = new AssistantAdminMessageListRequestDto
        {
            Rating = "down",
            Status = "Error",
            Tool = " buscar_transacoes ",
            UserId = UserA,
            From = new DateOnly(2026, 11, 1),
            To = new DateOnly(2026, 11, 30),
            Page = 3,
            PageSize = 20
        };

        // Act
        await CreateService().GetMessagesAsync(request);

        // Assert: 01/11 00:00 a 01/12 00:00 em Brasília; página 3 pula 40
        await _messages.Received(1).GetAnswersForAdminAsync(
            Arg.Is<AssistantAnswerAdminFilter>(filter =>
                filter.FromUtc == new DateTime(2026, 11, 1, 3, 0, 0, DateTimeKind.Utc)
                && filter.ToUtc == new DateTime(2026, 12, 1, 3, 0, 0, DateTimeKind.Utc)
                && filter.Status == AssistantMessageStatus.Error
                && filter.Rating == AssistantFeedbackRating.Down
                && !filter.WithoutRating
                && filter.ToolName == "buscar_transacoes"
                && filter.UserId == UserA),
            40,
            20);
    }

    [Fact]
    public async Task GetMessagesAsync_WithRatingNone_ShouldAskForUnratedAnswersOnly()
    {
        // Act
        await CreateService().GetMessagesAsync(new AssistantAdminMessageListRequestDto { Rating = "none" });

        // Assert
        await _messages.Received(1).GetAnswersForAdminAsync(
            Arg.Is<AssistantAnswerAdminFilter>(filter => filter.WithoutRating && filter.Rating == null && filter.FromUtc == null && filter.Status == null),
            0,
            20);
    }

    [Fact]
    public async Task GetMessagesAsync_ShouldReturnItemsWithMaskedEmailAndWithoutContent()
    {
        // Arrange
        var gone = Answer(UserGone);
        gone.Id = "6740e7a10000000000000011";
        gone.Feedback = null;
        _messages.GetAnswersForAdminAsync(Arg.Any<AssistantAnswerAdminFilter>(), Arg.Any<int>(), Arg.Any<int>())
            .Returns((new List<AssistantMessage> { Answer(), gone }, 42L));

        // Act
        var page = await CreateService().GetMessagesAsync(new AssistantAdminMessageListRequestDto { Page = 1, PageSize = 2 });
        var items = page.Items.ToList();

        // Assert
        Assert.Equal(42, page.TotalCount);
        Assert.Equal(21, page.TotalPages);
        Assert.Equal("lu***@gmail.com", items[0].MaskedEmail);
        Assert.Equal("down", items[0].Rating);
        Assert.Equal("wrong", items[0].FeedbackReason);
        Assert.Equal(["buscar_transacoes"], items[0].Tools);
        Assert.Equal(0.0004m, items[0].CostUsd);
        Assert.Equal(1800, items[0].LatencyMs);
        Assert.Null(items[1].MaskedEmail);
        Assert.Null(items[1].Rating);
        Assert.DoesNotContain(typeof(AssistantMessage).GetProperty(nameof(AssistantMessage.Content))!.Name,
            typeof(MoneyManager.Application.DTOs.Response.AssistantAdminMessageItemDto).GetProperties().Select(property => property.Name));
        await _users.Received(1).GetByIdAsync(UserA);
    }

    [Fact]
    public async Task GetMessageDetailAsync_ShouldReturnQuestionToolCallsAnswerUsageAndFeedback()
    {
        // Arrange
        var answer = Answer();
        _messages.GetByIdAsync(AnswerId).Returns(answer);
        _messages.GetQuestionForAnswerAsync("conv-1", UserA, answer.CreatedAt).Returns(new AssistantMessage
        {
            Role = AssistantMessageRole.User,
            Content = "Quanto gastei com iFood?",
            CreatedAt = new DateTime(2026, 11, 30, 15, 0, 0, DateTimeKind.Utc)
        });

        // Act
        var detail = await CreateService().GetMessageDetailAsync(AnswerId);

        // Assert
        Assert.Equal("Quanto gastei com iFood?", detail.Question);
        Assert.Equal("Você gastou R$ 120,00 com iFood.", detail.Answer);
        Assert.Equal(UserA, detail.UserId);
        Assert.Equal("lu***@gmail.com", detail.MaskedEmail);
        Assert.Equal(2, detail.ToolCalls.Count);
        Assert.Equal("{\"texto\":\"ifood\"}", detail.ToolCalls[0].ArgumentsJson);
        Assert.Equal("4 lançamentos", detail.ToolCalls[0].ResultSummary);
        Assert.False(detail.ToolCalls[1].IsSuccess);
        Assert.Equal("invalid_arguments", detail.ToolCalls[1].ErrorCode);
        Assert.Equal(2, detail.PromptVersion);
        Assert.Equal(100, detail.InputTokens);
        Assert.Equal(900, detail.CacheReadInputTokens);
        Assert.Equal(0.0004m, detail.CostUsd);
        Assert.Equal("down", detail.Feedback!.Rating);
        Assert.Equal("Faltou um pedido", detail.Feedback.Comment);
    }

    [Fact]
    public async Task GetMessageDetailAsync_WithoutQuestion_ShouldStillReturnTheAnswer()
    {
        // Arrange
        _messages.GetByIdAsync(AnswerId).Returns(Answer());

        // Act
        var detail = await CreateService().GetMessageDetailAsync(AnswerId);

        // Assert
        Assert.Null(detail.Question);
        Assert.Null(detail.QuestionAt);
    }

    [Theory]
    [InlineData("")]
    [InlineData("nao-e-object-id")]
    [InlineData(AnswerId)]
    public async Task GetMessageDetailAsync_WithInvalidOrMissingId_ShouldThrowNotFound(string id)
    {
        // Act & Assert: o id válido não existe no repositório simulado
        await Assert.ThrowsAsync<KeyNotFoundException>(() => CreateService().GetMessageDetailAsync(id));
    }

    [Fact]
    public async Task GetMessageDetailAsync_ForAQuestion_ShouldThrowNotFound()
    {
        // Arrange: o detalhe é de respostas; uma pergunta não é aberta por aqui
        var question = Answer();
        question.Role = AssistantMessageRole.User;
        _messages.GetByIdAsync(AnswerId).Returns(question);

        // Act & Assert
        await Assert.ThrowsAsync<KeyNotFoundException>(() => CreateService().GetMessageDetailAsync(AnswerId));
    }

    [Theory]
    [InlineData("luana@gmail.com", "lu***@gmail.com")]
    [InlineData("a@x.com", "a***@x.com")]
    [InlineData("  Jo.Silva@empresa.com.br ", "Jo***@empresa.com.br")]
    [InlineData("sem-arroba", "***")]
    [InlineData("@dominio.com", "***")]
    [InlineData("nome@", "***")]
    [InlineData(null, "***")]
    public void MaskEmail_ShouldKeepTwoLettersAndTheDomain(string? email, string expected)
    {
        // Act & Assert
        Assert.Equal(expected, AssistantMessageExplorerService.MaskEmail(email));
    }

    [Theory]
    [InlineData("up", "Ok", 1, 20, true)]
    [InlineData("none", null, 1, 100, true)]
    [InlineData("talvez", null, 1, 20, false)]
    [InlineData(null, "Processing", 1, 20, false)]
    [InlineData(null, null, 0, 20, false)]
    [InlineData(null, null, 1, 101, false)]
    public void Validator_ShouldAcceptOnlyKnownFiltersAndPageSizes(string? rating, string? status, int page, int pageSize, bool valid)
    {
        // Arrange
        var request = new AssistantAdminMessageListRequestDto { Rating = rating, Status = status, Page = page, PageSize = pageSize };

        // Act & Assert
        Assert.Equal(valid, new AssistantAdminMessageListValidator().Validate(request).IsValid);
    }

    [Fact]
    public void Validator_WithInvertedPeriodOrInvalidUserId_ShouldFail()
    {
        // Arrange
        var inverted = new AssistantAdminMessageListRequestDto { From = new DateOnly(2026, 11, 30), To = new DateOnly(2026, 11, 1) };
        var badUser = new AssistantAdminMessageListRequestDto { UserId = "abc" };

        // Act & Assert
        Assert.False(new AssistantAdminMessageListValidator().Validate(inverted).IsValid);
        Assert.False(new AssistantAdminMessageListValidator().Validate(badUser).IsValid);
    }
}
