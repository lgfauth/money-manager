using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.Features;
using MoneyManager.Application.DTOs.Response;
using MoneyManager.Application.Services.Assistant;

namespace MoneyManager.Presentation.Streaming;

/// <summary>
/// Escreve os eventos do assistente como Server-Sent Events (<c>text/event-stream</c>): cada
/// evento é <c>event: nome</c> e <c>data: json</c>, enviado na hora (sem buffering na aplicação nem
/// em proxy, pelo cabeçalho <c>X-Accel-Buffering: no</c>).
/// </summary>
public sealed class SseAssistantEventWriter : IAssistantEventWriter
{
    public const string ContentType = "text/event-stream; charset=utf-8";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly HttpResponse _response;

    public SseAssistantEventWriter(HttpResponse response)
    {
        _response = response;
    }

    /// <summary>Verdadeiro depois de <see cref="OpenAsync"/>: o status 200 já foi enviado.</summary>
    public bool IsOpen { get; private set; }

    public async Task OpenAsync(CancellationToken cancellationToken)
    {
        if (IsOpen)
            return;

        _response.StatusCode = StatusCodes.Status200OK;
        _response.ContentType = ContentType;
        _response.Headers.CacheControl = "no-cache, no-transform";
        _response.Headers["X-Accel-Buffering"] = "no";
        _response.HttpContext.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();

        IsOpen = true;
        await _response.StartAsync(cancellationToken);
    }

    public async Task WriteAsync(AssistantStreamEvent streamEvent, CancellationToken cancellationToken)
    {
        if (!IsOpen)
            await OpenAsync(cancellationToken);

        await _response.WriteAsync(Format(streamEvent), Encoding.UTF8, cancellationToken);
        await _response.Body.FlushAsync(cancellationToken);
    }

    /// <summary>Um evento SSE: nome, dados em JSON numa linha e uma linha em branco no fim.</summary>
    public static string Format(AssistantStreamEvent streamEvent)
    {
        var data = JsonSerializer.Serialize(streamEvent, streamEvent.GetType(), JsonOptions);
        return $"event: {streamEvent.EventName}\ndata: {data}\n\n";
    }
}
