using MoneyManager.Application.Services.Email;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Interfaces;

namespace MoneyManager.Application.Services;

/// <summary>
/// Entrada da fila de e-mails (<c>email_outbox</c>). A API nunca envia e-mail diretamente: grava o
/// item pendente aqui e o <c>EmailOutboxWorker</c> envia. Só os placeholders permitidos para o tipo
/// são guardados.
/// </summary>
public interface IEmailOutboxService
{
    /// <summary>Grava o e-mail na fila, pendente para envio imediato, e devolve o item criado.</summary>
    Task<EmailOutboxItem> EnqueueAsync(
        EmailType type,
        string? userId,
        string toEmail,
        IReadOnlyDictionary<string, string> placeholders);
}

public class EmailOutboxService : IEmailOutboxService
{
    private readonly IUnitOfWork _unitOfWork;

    public EmailOutboxService(IUnitOfWork unitOfWork)
    {
        _unitOfWork = unitOfWork;
    }

    public async Task<EmailOutboxItem> EnqueueAsync(
        EmailType type,
        string? userId,
        string toEmail,
        IReadOnlyDictionary<string, string> placeholders)
    {
        if (string.IsNullOrWhiteSpace(toEmail))
            throw new ArgumentException("O destinatário do e-mail é obrigatório.", nameof(toEmail));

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
            Status = EmailOutboxStatus.Pending,
            Attempts = 0,
            NextAttemptAt = now,
            CreatedAt = now,
            UpdatedAt = now,
        };

        return await _unitOfWork.EmailOutbox.AddAsync(item);
    }
}
