using Microsoft.AspNetCore.Http;
using MoneyManager.Application.DTOs.Response;
using MoneyManager.Presentation.Streaming;
using Xunit;

namespace MoneyManager.Tests.Presentation.Streaming;

public class SseAssistantEventWriterTests
{
    private static DefaultHttpContext NewContext()
    {
        var context = new DefaultHttpContext();
        context.Response.Body = new MemoryStream();
        return context;
    }

    private static string Body(HttpContext context)
    {
        context.Response.Body.Position = 0;
        return new StreamReader(context.Response.Body).ReadToEnd();
    }

    [Fact]
    public async Task OpenAsync_ShouldSetEventStreamHeadersWithoutBuffering()
    {
        // Arrange
        var context = NewContext();
        var writer = new SseAssistantEventWriter(context.Response);

        // Act
        await writer.OpenAsync(CancellationToken.None);

        // Assert
        Assert.True(writer.IsOpen);
        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
        Assert.Equal("text/event-stream; charset=utf-8", context.Response.ContentType);
        Assert.Equal("no-cache, no-transform", context.Response.Headers.CacheControl);
        Assert.Equal("no", context.Response.Headers["X-Accel-Buffering"]);
    }

    [Fact]
    public async Task WriteAsync_ShouldWriteEventNameAndCamelCaseJsonData()
    {
        // Arrange
        var context = NewContext();
        var writer = new SseAssistantEventWriter(context.Response);
        await writer.OpenAsync(CancellationToken.None);

        // Act
        await writer.WriteAsync(new AssistantToolStartEvent("toolu_1", "buscar_transacoes", "Consultando suas transações..."), CancellationToken.None);
        await writer.WriteAsync(new AssistantTextDeltaEvent("Linha 1\nLinha 2 \"citação\""), CancellationToken.None);

        // Assert: quebras de linha do texto ficam escapadas no JSON, numa única linha "data:"
        Assert.Equal(
            "event: tool_start\ndata: {\"toolUseId\":\"toolu_1\",\"toolName\":\"buscar_transacoes\",\"label\":\"Consultando suas transa\\u00E7\\u00F5es...\"}\n\n" +
            "event: text_delta\ndata: {\"text\":\"Linha 1\\nLinha 2 \\u0022cita\\u00E7\\u00E3o\\u0022\"}\n\n",
            Body(context));
    }

    [Fact]
    public void Format_ShouldNotSerializeEventNameAndShouldKeepNulls()
    {
        // Act
        var formatted = SseAssistantEventWriter.Format(new AssistantErrorEvent(null, null, "Error", "internal_error", "Tente novamente."));

        // Assert
        Assert.Equal(
            "event: error\ndata: {\"conversationId\":null,\"messageId\":null,\"status\":\"Error\",\"errorCode\":\"internal_error\",\"message\":\"Tente novamente.\"}\n\n",
            formatted);
        Assert.DoesNotContain("eventName", formatted);
    }

    [Fact]
    public async Task WriteAsync_BeforeOpen_ShouldOpenFirst()
    {
        // Arrange
        var context = NewContext();
        var writer = new SseAssistantEventWriter(context.Response);

        // Act
        await writer.WriteAsync(new AssistantTextDeltaEvent("oi"), CancellationToken.None);

        // Assert
        Assert.True(writer.IsOpen);
        Assert.Equal("text/event-stream; charset=utf-8", context.Response.ContentType);
    }
}
