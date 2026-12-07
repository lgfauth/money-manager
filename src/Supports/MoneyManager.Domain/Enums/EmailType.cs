using System.Text.Json.Serialization;

namespace MoneyManager.Domain.Enums;

/// <summary>
/// Tipos de e-mail enviados pelo sistema. Cada tipo tem um template (assunto e corpo) e uma lista
/// de placeholders permitidos e obrigatórios no <c>EmailTemplateCatalog</c>.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum EmailType
{
    /// <summary>Confirmação do e-mail, no cadastro e na troca de e-mail.</summary>
    EmailConfirmation,

    /// <summary>Link de recuperação de senha.</summary>
    PasswordReset,

    /// <summary>Aviso de que a senha foi alterada.</summary>
    PasswordChanged,

    /// <summary>Aviso, ao endereço antigo, de que o e-mail da conta foi trocado.</summary>
    EmailChangedNotice
}
