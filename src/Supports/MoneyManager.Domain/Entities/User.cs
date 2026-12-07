using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using MoneyManager.Domain.Enums;

namespace MoneyManager.Domain.Entities;

[BsonIgnoreExtraElements]
public class User
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string Id { get; set; } = ObjectId.GenerateNewId().ToString();

    [BsonElement("name")]
    public string Name { get; set; } = string.Empty;

    [BsonElement("email")]
    public string Email { get; set; } = string.Empty;

    [BsonElement("passwordHash")]
    public string PasswordHash { get; set; } = string.Empty;

    [BsonElement("fullName")]
    public string? FullName { get; set; }

    [BsonElement("phone")]
    public string? Phone { get; set; }

    [BsonElement("profilePicture")]
    public string? ProfilePicture { get; set; }

    [BsonElement("preferredLanguage")]
    public string? PreferredLanguage { get; set; } = "pt-BR";

    [BsonElement("status")]
    public UserStatus Status { get; set; } = UserStatus.Active;

    [BsonElement("createdAt")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [BsonElement("updatedAt")]
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    [BsonElement("termsAcceptedAt")]
    [BsonIgnoreIfNull]
    public DateTime? TermsAcceptedAt { get; set; }

    [BsonElement("termsVersion")]
    [BsonIgnoreIfNull]
    public string? TermsVersion { get; set; }

    /// <summary>Quando o e-mail atual foi confirmado; vazio enquanto não confirmado.</summary>
    [BsonElement("emailConfirmedAt")]
    [BsonIgnoreIfNull]
    public DateTime? EmailConfirmedAt { get; set; }

    /// <summary>
    /// Prazo para confirmar o e-mail (cadastro ou troca de e-mail + 7 dias). Vazio nos usuários
    /// cadastrados antes da confirmação de e-mail existir, que nunca são bloqueados por ela.
    /// </summary>
    [BsonElement("emailConfirmationDeadline")]
    [BsonIgnoreIfNull]
    public DateTime? EmailConfirmationDeadline { get; set; }

    [BsonElement("isDeleted")]
    public bool IsDeleted { get; set; }

    [BsonElement("refreshToken")]
    [BsonIgnoreIfNull]
    public string? RefreshToken { get; set; }

    [BsonElement("refreshTokenExpiry")]
    [BsonIgnoreIfNull]
    public DateTime? RefreshTokenExpiry { get; set; }

    [BsonElement("bankMcpApiKey")]
    [BsonIgnoreIfNull]
    public string? BankMcpApiKey { get; set; }

    [BsonElement("bankMcpKeyExpiredAt")]
    [BsonIgnoreIfNull]
    public DateTime? BankMcpKeyExpiredAt { get; set; }

    [BsonElement("hasMigratedOpenBankingCategories")]
    public bool HasMigratedOpenBankingCategories { get; set; }
}
