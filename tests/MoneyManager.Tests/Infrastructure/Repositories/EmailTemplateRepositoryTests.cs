using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Infrastructure.Repositories;
using Xunit;

namespace MoneyManager.Tests.Infrastructure.Repositories;

public class EmailTemplateRepositoryTests
{
    private static readonly DateTime Now = new(2026, 12, 7, 15, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void CollectionName_ShouldBeEmailTemplates()
    {
        Assert.Equal("email_templates", EmailTemplateRepository.CollectionName);
    }

    [Fact]
    public void Serialization_ShouldStoreTheTypeNameAsId()
    {
        // Arrange
        var template = new EmailTemplate
        {
            Type = EmailType.PasswordReset,
            Subject = "Assunto",
            Markdown = "Corpo",
            Html = "<p>Corpo</p>",
            Text = "Corpo",
            UpdatedAt = Now,
            UpdatedBy = "ana",
        };

        // Act
        var document = template.ToBsonDocument();
        var roundTrip = BsonSerializer.Deserialize<EmailTemplate>(document);

        // Assert — o tipo é o _id, então há no máximo um template por tipo
        Assert.Equal(new BsonString("PasswordReset"), document["_id"]);
        Assert.Equal("Assunto", document["subject"].AsString);
        Assert.Equal("Corpo", document["markdown"].AsString);
        Assert.Equal("<p>Corpo</p>", document["html"].AsString);
        Assert.Equal("Corpo", document["text"].AsString);
        Assert.Equal("ana", document["updatedBy"].AsString);
        Assert.Equal(EmailType.PasswordReset, roundTrip.Type);
        Assert.Equal(Now, roundTrip.UpdatedAt);
    }

    [Fact]
    public void BuildTypeFilter_ShouldMatchTheTypeId()
    {
        // Act
        var filter = Render(EmailTemplateRepository.BuildTypeFilter(EmailType.EmailConfirmation));

        // Assert
        Assert.Equal(new BsonDocument("_id", "EmailConfirmation"), filter);
    }

    [Fact]
    public void BuildInsertIfMissingUpdate_ShouldOnlySetFieldsOnInsert()
    {
        // Arrange
        var template = new EmailTemplate
        {
            Type = EmailType.PasswordChanged,
            Subject = "Assunto",
            Markdown = "Corpo",
            Html = "<p>Corpo</p>",
            Text = "Corpo",
            UpdatedAt = Now,
            UpdatedBy = EmailTemplate.SystemUser,
        };

        // Act
        var update = Render(EmailTemplateRepository.BuildInsertIfMissingUpdate(template));

        // Assert — sem $set: um template existente nunca é alterado
        Assert.Equal(["$setOnInsert"], update.Names);
        Assert.Equal(new BsonDocument
        {
            { "subject", "Assunto" },
            { "markdown", "Corpo" },
            { "html", "<p>Corpo</p>" },
            { "text", "Corpo" },
            { "updatedAt", Now },
            { "updatedBy", "system" },
        }, update["$setOnInsert"].AsBsonDocument);
    }

    private static RenderArgs<EmailTemplate> RenderArgs() =>
        new(BsonSerializer.LookupSerializer<EmailTemplate>(), BsonSerializer.SerializerRegistry);

    private static BsonDocument Render(FilterDefinition<EmailTemplate> filter) => filter.Render(RenderArgs());

    private static BsonDocument Render(UpdateDefinition<EmailTemplate> update) => update.Render(RenderArgs()).AsBsonDocument;
}
