using System.Net;
using System.Text;
using System.Text.Json;
using Xunit;
using MoneyManager.Infrastructure.Services.AI;

namespace MoneyManager.Tests.Infrastructure.Services;

public class AnthropicReceiptAnalysisServiceTests
{
    private const string ReceiptJson =
        "{\"description\":\"Mercado X\",\"amount\":123.45,\"date\":\"2026-11-04\",\"transactionType\":\"expense\",\"categoryHint\":\"Alimentação\",\"paymentMethod\":null,\"installments\":null,\"notes\":null,\"confidence\":0.9}";

    private static AnthropicReceiptAnalysisService CreateService(string responseBody, HttpStatusCode status = HttpStatusCode.OK)
        => CreateService(new StubHandler(status, responseBody));

    private static AnthropicReceiptAnalysisService CreateService(HttpMessageHandler handler, string? apiKey = "test-key")
    {
        var settings = new AnthropicSettings(apiKey, "claude-haiku-5-5");
        var client = AnthropicServiceCollectionExtensions.CreateClient(new HttpClient(handler), settings, TimeSpan.FromSeconds(100));
        return new AnthropicReceiptAnalysisService(client, settings);
    }

    private static string Escape(string value) => value.Replace("\\", "\\\\").Replace("\"", "\\\"");

    [Fact]
    public async Task AnalyzeAsync_WhenResponseStartsWithThinkingBlock_ShouldReadTextBlock()
    {
        // Arrange
        var body = $"{{\"content\":[{{\"type\":\"thinking\",\"thinking\":\"\",\"signature\":\"sig\"}},{{\"type\":\"text\",\"text\":\"{Escape(ReceiptJson)}\"}}],\"stop_reason\":\"end_turn\"}}";
        var service = CreateService(body);

        // Act
        var result = await service.AnalyzeAsync("base64", "image/png");

        // Assert
        Assert.Equal("Mercado X", result.Description);
        Assert.Equal(123.45m, result.Amount);
        Assert.Equal(new DateOnly(2026, 11, 4), result.Date);
        Assert.Equal("Alimentação", result.CategoryHint);
    }

    [Fact]
    public async Task AnalyzeAsync_WithOnlyTextBlock_ShouldParseResult()
    {
        // Arrange
        var body = $"{{\"content\":[{{\"type\":\"text\",\"text\":\"{Escape(ReceiptJson)}\"}}],\"stop_reason\":\"end_turn\"}}";
        var service = CreateService(body);

        // Act
        var result = await service.AnalyzeAsync("base64", "image/png");

        // Assert
        Assert.Equal("expense", result.TransactionType);
        Assert.Equal(0.9m, result.Confidence);
    }

    [Fact]
    public async Task AnalyzeAsync_WhenTruncatedDuringThinking_ShouldThrowFailure()
    {
        // Arrange
        var body = "{\"content\":[{\"type\":\"thinking\",\"thinking\":\"\",\"signature\":\"sig\"}],\"stop_reason\":\"max_tokens\"}";
        var service = CreateService(body);

        // Act & Assert
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => service.AnalyzeAsync("base64", "image/png"));
        Assert.Contains("Falha", ex.Message);
    }

    [Fact]
    public async Task AnalyzeAsync_WhenRefused_ShouldThrowFailure()
    {
        // Arrange
        var body = "{\"content\":[],\"stop_reason\":\"refusal\"}";
        var service = CreateService(body);

        // Act & Assert
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => service.AnalyzeAsync("base64", "image/png"));
        Assert.Contains("recusou", ex.Message);
    }

    [Fact]
    public async Task AnalyzeAsync_ShouldSendRequestWithThinkingDisabledAndLowMaxTokens()
    {
        // Arrange
        var body = $"{{\"content\":[{{\"type\":\"text\",\"text\":\"{Escape(ReceiptJson)}\"}}],\"stop_reason\":\"end_turn\"}}";
        var handler = new StubHandler(HttpStatusCode.OK, body);
        var service = CreateService(handler);

        // Act
        await service.AnalyzeAsync("base64", "image/png");

        // Assert
        using var request = JsonDocument.Parse(handler.LastRequestBody!);
        Assert.Equal("disabled", request.RootElement.GetProperty("thinking").GetProperty("type").GetString());
        Assert.Equal(1024, request.RootElement.GetProperty("max_tokens").GetInt32());
    }

    [Fact]
    public async Task AnalyzeAsync_ShouldSendTodaysDateInPrompt()
    {
        // Arrange
        var body = $"{{\"content\":[{{\"type\":\"text\",\"text\":\"{Escape(ReceiptJson)}\"}}],\"stop_reason\":\"end_turn\"}}";
        var handler = new StubHandler(HttpStatusCode.OK, body);
        var service = CreateService(handler);
        var today = DateOnly.FromDateTime(DateTime.UtcNow).ToString("yyyy-MM-dd");

        // Act
        await service.AnalyzeAsync("base64", "image/png");

        // Assert
        using var request = JsonDocument.Parse(handler.LastRequestBody!);
        var prompt = request.RootElement.GetProperty("messages")[0].GetProperty("content")[1].GetProperty("text").GetString();
        Assert.Contains($"Today's date is {today}.", prompt);
    }

    [Fact]
    public async Task AnalyzeAsync_WhenNetworkFails_ShouldThrowUnavailable()
    {
        // Arrange
        var service = CreateService(new ThrowingHandler());

        // Act & Assert
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => service.AnalyzeAsync("base64", "image/png"));
        Assert.Equal("Serviço de análise indisponível.", ex.Message);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    public async Task AnalyzeAsync_WhenApiReturnsErrorStatus_ShouldThrowFailureWithSingleRequest(HttpStatusCode status)
    {
        // Arrange
        var handler = new StubHandler(status, "{\"type\":\"error\",\"error\":{\"type\":\"api_error\",\"message\":\"erro da api\"}}");
        var service = CreateService(handler);

        // Act
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => service.AnalyzeAsync("base64", "image/png"));

        // Assert
        Assert.StartsWith("Falha na extração do comprovante. Status:", ex.Message);
        Assert.DoesNotContain("indisponível", ex.Message);
        Assert.Equal(1, handler.CallCount);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("${Anthropic__ApiKey}")]
    public async Task AnalyzeAsync_WhenKeyNotConfigured_ShouldThrowUnavailableWithoutRequest(string? apiKey)
    {
        // Arrange
        var handler = new StubHandler(HttpStatusCode.OK, "{}");
        var service = CreateService(handler, apiKey);

        // Act
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => service.AnalyzeAsync("base64", "image/png"));

        // Assert
        Assert.Contains("indisponível", ex.Message);
        Assert.Equal(0, handler.CallCount);
    }

    [Fact]
    public async Task AnalyzeAsync_ShouldSendModelImageBlockAndPromptInOrder()
    {
        // Arrange
        var body = $"{{\"content\":[{{\"type\":\"text\",\"text\":\"{Escape(ReceiptJson)}\"}}],\"stop_reason\":\"end_turn\"}}";
        var handler = new StubHandler(HttpStatusCode.OK, body);
        var service = CreateService(handler);

        // Act
        await service.AnalyzeAsync("aW1n", "image/jpeg");

        // Assert
        using var request = JsonDocument.Parse(handler.LastRequestBody!);
        var root = request.RootElement;
        Assert.Equal("claude-haiku-5-5", root.GetProperty("model").GetString());
        var message = root.GetProperty("messages")[0];
        Assert.Equal("user", message.GetProperty("role").GetString());
        var image = message.GetProperty("content")[0];
        Assert.Equal("image", image.GetProperty("type").GetString());
        Assert.Equal("base64", image.GetProperty("source").GetProperty("type").GetString());
        Assert.Equal("image/jpeg", image.GetProperty("source").GetProperty("media_type").GetString());
        Assert.Equal("aW1n", image.GetProperty("source").GetProperty("data").GetString());
        Assert.Equal("text", message.GetProperty("content")[1].GetProperty("type").GetString());
        Assert.False(root.TryGetProperty("output_config", out _));
    }

    private sealed class ThrowingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => throw new HttpRequestException("rede indisponível");
    }

    private sealed class StubHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public string? LastRequestBody { get; private set; }
        public int CallCount { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            CallCount++;
            LastRequestBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(status)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            };
        }
    }
}
