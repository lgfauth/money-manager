using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MoneyManager.Application.Services.Email;

namespace MoneyManager.Infrastructure.Services.Email;

/// <summary>
/// Provedor <c>Resend</c>: <c>POST /emails</c> da API HTTP do Resend, pelo <see cref="HttpClient"/>
/// nomeado <see cref="EmailServiceCollectionExtensions.ResendHttpClientName"/>, sem pacote do Resend.
/// O ID do item da fila vai como <c>Idempotency-Key</c>, para uma nova tentativa depois de um tempo
/// esgotado não duplicar o e-mail. Os cabeçalhos extras do item (ex.: <c>List-Unsubscribe</c>) vão no
/// campo <c>headers</c>. Erro de rede, tempo esgotado, 429 e 5xx são temporários; os demais
/// 4xx são recusas definitivas. Logs e motivos levam só o status e o código de erro do Resend —
/// nunca o endereço, o assunto, o conteúdo, os cabeçalhos ou o corpo da resposta.
/// </summary>
public sealed class ResendEmailSender : IEmailSender
{
    private readonly HttpClient _httpClient;
    private readonly EmailOptions _options;
    private readonly ILogger<ResendEmailSender> _logger;

    public ResendEmailSender(HttpClient httpClient, IOptions<EmailOptions> options, ILogger<ResendEmailSender> logger)
    {
        _httpClient = httpClient;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<EmailSendResult> SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "emails")
        {
            Content = JsonContent.Create(new ResendEmailRequest(
                From: FormatFrom(_options.FromName, _options.FromAddress),
                To: [message.To],
                Subject: message.Subject,
                Html: message.Html,
                Text: message.Text,
                Headers: message.Headers is { Count: > 0 } headers ? new Dictionary<string, string>(headers) : null)),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.ResendApiKey);
        request.Headers.TryAddWithoutValidation("Idempotency-Key", $"email-outbox-{message.OutboxItemId}");

        HttpResponseMessage response;
        try
        {
            response = await _httpClient.SendAsync(request, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            _logger.LogWarning(
                "Falha de comunicação com o Resend ({ErrorType}) no e-mail {EmailType}: item {OutboxItemId}, usuário {UserId}",
                ex.GetType().Name, message.Type, message.OutboxItemId, message.UserId ?? "-");
            return EmailSendResult.Transient("Falha de comunicação com o Resend");
        }

        using (response)
        {
            if (response.IsSuccessStatusCode)
            {
                _logger.LogInformation(
                    "E-mail {EmailType} enviado pelo Resend: item {OutboxItemId}, usuário {UserId}",
                    message.Type, message.OutboxItemId, message.UserId ?? "-");
                return EmailSendResult.Sent();
            }

            var status = (int)response.StatusCode;
            var errorName = await ReadErrorNameAsync(response, cancellationToken);
            var reason = errorName is null ? $"Resend respondeu {status}" : $"Resend respondeu {status} ({errorName})";

            _logger.LogWarning(
                "Resend recusou o e-mail {EmailType} com {StatusCode} {ErrorName}: item {OutboxItemId}, usuário {UserId}",
                message.Type, status, errorName ?? "-", message.OutboxItemId, message.UserId ?? "-");

            return IsTransient(response.StatusCode)
                ? EmailSendResult.Transient(reason)
                : EmailSendResult.Permanent(reason);
        }
    }

    /// <summary>429 e 5xx passam sozinhos; os demais 4xx não mudam numa nova tentativa.</summary>
    public static bool IsTransient(HttpStatusCode statusCode)
        => statusCode == HttpStatusCode.TooManyRequests || (int)statusCode >= 500;

    /// <summary>Remetente no formato <c>Nome &lt;endereco&gt;</c>, ou só o endereço sem nome.</summary>
    public static string FormatFrom(string? name, string address)
    {
        var cleanName = (name ?? string.Empty).Replace("\"", string.Empty).Replace("<", string.Empty).Replace(">", string.Empty).Trim();
        return cleanName.Length == 0 ? address.Trim() : $"{cleanName} <{address.Trim()}>";
    }

    // Só o código de erro ("name", ex.: validation_error): a mensagem pode citar o destinatário
    private static async Task<string?> ReadErrorNameAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("name", out var name)
                && name.ValueKind == JsonValueKind.String)
            {
                var value = name.GetString();
                // Códigos do Resend são curtos, em snake_case; qualquer outra coisa é descartada
                return value is { Length: > 0 and <= 64 } && value.All(c => char.IsAsciiLetterLower(c) || c == '_')
                    ? value
                    : null;
            }
        }
        catch (Exception ex) when (ex is JsonException or HttpRequestException or NotSupportedException)
        {
            // Corpo ausente ou fora do formato: fica só o status
        }

        return null;
    }

    private sealed record ResendEmailRequest(
        [property: JsonPropertyName("from")] string From,
        [property: JsonPropertyName("to")] string[] To,
        [property: JsonPropertyName("subject")] string Subject,
        [property: JsonPropertyName("html")] string Html,
        [property: JsonPropertyName("text")] string Text,
        [property: JsonPropertyName("headers"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Dictionary<string, string>? Headers);
}
