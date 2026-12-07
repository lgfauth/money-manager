using MongoDB.Driver;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Interfaces;
using MoneyManager.Infrastructure.Data;

namespace MoneyManager.Infrastructure.Repositories;

public class EmailTemplateRepository : IEmailTemplateRepository
{
    public const string CollectionName = "email_templates";

    private readonly IMongoCollection<EmailTemplate> _collection;

    public EmailTemplateRepository(MongoContext context)
    {
        _collection = context.GetCollection<EmailTemplate>(CollectionName);
    }

    public async Task<EmailTemplate?> GetAsync(EmailType type)
    {
        return await _collection.Find(BuildTypeFilter(type)).FirstOrDefaultAsync();
    }

    public async Task<IReadOnlyList<EmailTemplate>> GetAllAsync()
    {
        return await _collection.Find(Builders<EmailTemplate>.Filter.Empty).ToListAsync();
    }

    public async Task SaveAsync(EmailTemplate template)
    {
        await _collection.ReplaceOneAsync(
            BuildTypeFilter(template.Type),
            template,
            new ReplaceOptions { IsUpsert = true });
    }

    public async Task<bool> AddIfMissingAsync(EmailTemplate template)
    {
        try
        {
            var result = await _collection.UpdateOneAsync(
                BuildTypeFilter(template.Type),
                BuildInsertIfMissingUpdate(template),
                new UpdateOptions { IsUpsert = true });

            return result.UpsertedId is not null;
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            // Outra instância criou o mesmo template ao mesmo tempo: o existente fica como está
            return false;
        }
    }

    /// <summary>Filtro pelo tipo, que é o identificador do documento.</summary>
    public static FilterDefinition<EmailTemplate> BuildTypeFilter(EmailType type)
        => Builders<EmailTemplate>.Filter.Eq(t => t.Type, type);

    /// <summary>
    /// Só <c>$setOnInsert</c>: num upsert, preenche o documento novo e não muda nada no existente.
    /// </summary>
    public static UpdateDefinition<EmailTemplate> BuildInsertIfMissingUpdate(EmailTemplate template)
        => Builders<EmailTemplate>.Update
            .SetOnInsert(t => t.Subject, template.Subject)
            .SetOnInsert(t => t.Markdown, template.Markdown)
            .SetOnInsert(t => t.Html, template.Html)
            .SetOnInsert(t => t.Text, template.Text)
            .SetOnInsert(t => t.UpdatedAt, template.UpdatedAt)
            .SetOnInsert(t => t.UpdatedBy, template.UpdatedBy);
}
