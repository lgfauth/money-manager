namespace MoneyManager.Presentation.Models;

public sealed class ApiErrorResponse
{
    public int StatusCode { get; init; }

    public string Message { get; init; } = string.Empty;

    public List<string> Errors { get; init; } = [];

    public string TraceId { get; init; } = string.Empty;

    public string Path { get; init; } = string.Empty;

    public DateTime TimestampUtc { get; init; } = DateTime.UtcNow;

    public string? Details { get; init; }

    /// <summary>
    /// Código estável do motivo do erro, para o frontend escolher a mensagem (ex.: <c>token_expired</c>).
    /// Vazio nos erros sem motivo específico.
    /// </summary>
    public string? Code { get; init; }

    /// <summary>Segundos até a próxima tentativa ser aceita, nos erros de limite (429).</summary>
    public int? RetryAfterSeconds { get; init; }
}