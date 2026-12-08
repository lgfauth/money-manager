using MoneyManager.Application.Services.Email;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Interfaces;

namespace MoneyManager.Application.Services;

/// <summary>
/// Entrada da fila de e-mails (<c>email_outbox</c>). A API nunca envia e-mail diretamente: grava o
/// item pendente aqui e o <c>EmailOutboxWorker</c> envia. Só os placeholders permitidos para o tipo
/// são guardados, junto com os cabeçalhos extras, quando houver.
/// </summary>
public interface IEmailOutboxService
{
    /// <summary>Grava o e-mail na fila, pendente para envio imediato, e devolve o item criado.</summary>
    Task<EmailOutboxItem> EnqueueAsync(
        EmailType type,
        string? userId,
        string toEmail,
        IReadOnlyDictionary<string, string> placeholders);

    /// <summary>
    /// Igual à outra sobrecarga, com cabeçalhos extras do e-mail (ex.: <c>List-Unsubscribe</c>).
    /// Nome inválido ou valor com quebra de linha lança <see cref="ArgumentException"/>; sem
    /// cabeçalhos, o item fica igual ao da outra sobrecarga.
    /// </summary>
    Task<EmailOutboxItem> EnqueueAsync(
        EmailType type,
        string? userId,
        string toEmail,
        IReadOnlyDictionary<string, string> placeholders,
        IReadOnlyDictionary<string, string>? headers);
}

public class EmailOutboxService : IEmailOutboxService
{
    private readonly IUnitOfWork _unitOfWork;

    public EmailOutboxService(IUnitOfWork unitOfWork)
    {
        _unitOfWork = unitOfWork;
    }

    public Task<EmailOutboxItem> EnqueueAsync(
        EmailType type,
        string? userId,
        string toEmail,
        IReadOnlyDictionary<string, string> placeholders)
        => EnqueueAsync(type, userId, toEmail, placeholders, headers: null);

    public async Task<EmailOutboxItem> EnqueueAsync(
        EmailType type,
        string? userId,
        string toEmail,
        IReadOnlyDictionary<string, string> placeholders,
        IReadOnlyDictionary<string, string>? headers)
    {
        if (string.IsNullOrWhiteSpace(toEmail))
            throw new ArgumentException("O destinatário do e-mail é obrigatório.", nameof(toEmail));

        var itemHeaders = BuildHeaders(headers);

        var definition = EmailTemplateCatalog.Get(type);
        var allowed = definition.AllowedPlaceholders.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var now = DateTime.UtcNow;

        var item = new EmailOutboxItem
        {
            UserId = string.IsNullOrWhiteSpace(userId) ? null : userId,
            ToEmail = toEmail.Trim(),
            Type = type,
            Placeholders = placeholders
                .Where(p => allowed.Contains(p.Key))
                .ToDictionary(p => p.Key.ToLowerInvariant(), p => p.Value ?? string.Empty),
            Headers = itemHeaders,
            Status = EmailOutboxStatus.Pending,
            Attempts = 0,
            NextAttemptAt = now,
            CreatedAt = now,
            UpdatedAt = now,
        };

        return await _unitOfWork.EmailOutbox.AddAsync(item);
    }

    /// <summary>
    /// Cabeçalhos validados, ou <c>null</c> quando não há nenhum. O nome segue o formato de
    /// cabeçalho (letras, números e hífen) e o valor não pode ter quebra de linha, que permitiria
    /// injetar outros cabeçalhos.
    /// </summary>
    private static Dictionary<string, string>? BuildHeaders(IReadOnlyDictionary<string, string>? headers)
    {
        if (headers is null || headers.Count == 0)
            return null;

        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in headers)
        {
            var trimmedName = name?.Trim() ?? string.Empty;
            if (trimmedName.Length == 0 || !trimmedName.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'))
                throw new ArgumentException("Nome de cabeçalho de e-mail inválido.", nameof(headers));

            if (string.IsNullOrWhiteSpace(value) || value.Contains('\r') || value.Contains('\n'))
                throw new ArgumentException($"Valor inválido no cabeçalho de e-mail {trimmedName}.", nameof(headers));

            result[trimmedName] = value.Trim();
        }

        return result;
    }
}
