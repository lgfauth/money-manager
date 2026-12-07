using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;

namespace MoneyManager.Domain.Interfaces;

/// <summary>
/// Templates editáveis dos e-mails (coleção <c>email_templates</c>), um por tipo. Não segue
/// <see cref="IRepository{T}"/>: o identificador é o tipo e não há usuário nem exclusão.
/// </summary>
public interface IEmailTemplateRepository
{
    /// <summary>Template do tipo, ou nulo se ainda não foi criado.</summary>
    Task<EmailTemplate?> GetAsync(EmailType type);

    /// <summary>Todos os templates gravados.</summary>
    Task<IReadOnlyList<EmailTemplate>> GetAllAsync();

    /// <summary>Grava o template do tipo, criando-o se não existir.</summary>
    Task SaveAsync(EmailTemplate template);

    /// <summary>
    /// Cria o template só se o tipo ainda não tiver um; um template existente nunca é alterado.
    /// Devolve <c>true</c> quando criou.
    /// </summary>
    Task<bool> AddIfMissingAsync(EmailTemplate template);
}
