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
    EmailChangedNotice,

    /// <summary>Lembrete de ausência (45 dias sem acesso), com link para desativar os lembretes.</summary>
    InactivityReminder,

    /// <summary>Aviso final de inatividade (60 dias sem acesso), com a data a partir da qual a conta pode ser excluída.</summary>
    InactivityFinalNotice,

    /// <summary>
    /// Aviso de que a conta foi excluída por inatividade, com link para criar uma conta nova. Vai
    /// para a fila sem vínculo com o usuário, para não ser apagado junto com a conta.
    /// </summary>
    InactiveAccountDeleted
}
