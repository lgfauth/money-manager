using System.Text.Encodings.Web;
using System.Text.Unicode;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;

namespace MoneyManager.Application.Services.Email;

/// <summary>Assunto e corpo de um template, já em HTML e em texto puro, com placeholders <c>{{nome}}</c>.</summary>
public sealed record EmailTemplateContent(string Subject, string Html, string Text);

/// <summary>
/// Definição de um tipo de e-mail: placeholders permitidos e obrigatórios, template padrão
/// (Markdown, HTML e texto prontos no código) e dados de exemplo da pré-visualização.
/// </summary>
public sealed record EmailTypeDefinition(
    EmailType Type,
    string DisplayName,
    IReadOnlyList<string> AllowedPlaceholders,
    IReadOnlyList<string> RequiredPlaceholders,
    string DefaultSubject,
    string DefaultMarkdown,
    string DefaultHtml,
    string DefaultText,
    IReadOnlyDictionary<string, string> SampleValues)
{
    /// <summary>Template padrão, usado enquanto não houver template editado.</summary>
    public EmailTemplateContent DefaultContent => new(DefaultSubject, DefaultHtml, DefaultText);
}

/// <summary>
/// Catálogo dos tipos de e-mail e do layout fixo (cabeçalho com a marca e rodapé de mensagem
/// automática). O admin edita só o assunto e o conteúdo; o layout fica no código.
/// </summary>
public static class EmailTemplateCatalog
{
    public const string Name = "nome";
    public const string Link = "link";
    public const string Validity = "validade";
    public const string Email = "email";

    /// <summary>Todos os placeholders conhecidos pelo sistema.</summary>
    public static IReadOnlyList<string> KnownPlaceholders { get; } = [Name, Link, Validity, Email];

    public const string BrandName = "MoneyManager";

    public const string FooterText =
        "Este é um e-mail automático do MoneyManager. Não responda esta mensagem.";

    private static readonly IReadOnlyDictionary<EmailType, EmailTypeDefinition> Definitions =
        new Dictionary<EmailType, EmailTypeDefinition>
        {
            [EmailType.EmailConfirmation] = new(
                EmailType.EmailConfirmation,
                "Confirmação de e-mail",
                AllowedPlaceholders: [Name, Link, Validity, Email],
                RequiredPlaceholders: [Link],
                DefaultSubject: "Confirme seu e-mail no MoneyManager",
                DefaultMarkdown:
                    """
                    Olá, {{nome}}!

                    Para confirmar que **{{email}}** é o seu e-mail no MoneyManager, use o link abaixo:

                    [Confirmar meu e-mail]({{link}})

                    Se o link não abrir, copie e cole este endereço no navegador: {{link}}

                    O link vale por {{validade}}. Se você não criou uma conta no MoneyManager, ignore este e-mail.
                    """,
                DefaultHtml:
                    """
                    <p>Olá, {{nome}}!</p>
                    <p>Para confirmar que <strong>{{email}}</strong> é o seu e-mail no MoneyManager, use o link abaixo:</p>
                    <p><a href="{{link}}">Confirmar meu e-mail</a></p>
                    <p>Se o link não abrir, copie e cole este endereço no navegador: {{link}}</p>
                    <p>O link vale por {{validade}}. Se você não criou uma conta no MoneyManager, ignore este e-mail.</p>
                    """,
                DefaultText:
                    """
                    Olá, {{nome}}!

                    Para confirmar que {{email}} é o seu e-mail no MoneyManager, abra o link abaixo:

                    {{link}}

                    O link vale por {{validade}}. Se você não criou uma conta no MoneyManager, ignore este e-mail.
                    """,
                SampleValues: new Dictionary<string, string>
                {
                    [Name] = "Maria",
                    [Link] = "https://moneymanager.com.br/confirm-email?token=exemplo",
                    [Validity] = "7 dias",
                    [Email] = "maria@exemplo.com",
                }),

            [EmailType.PasswordReset] = new(
                EmailType.PasswordReset,
                "Recuperação de senha",
                AllowedPlaceholders: [Name, Link, Validity],
                RequiredPlaceholders: [Link],
                DefaultSubject: "Redefinição de senha do MoneyManager",
                DefaultMarkdown:
                    """
                    Olá, {{nome}}!

                    Recebemos um pedido para redefinir a senha da sua conta no MoneyManager. Para criar uma nova senha, use o link abaixo:

                    [Criar nova senha]({{link}})

                    Se o link não abrir, copie e cole este endereço no navegador: {{link}}

                    O link vale por {{validade}} e só pode ser usado uma vez. Se você não pediu a redefinição, ignore este e-mail: sua senha continua a mesma.
                    """,
                DefaultHtml:
                    """
                    <p>Olá, {{nome}}!</p>
                    <p>Recebemos um pedido para redefinir a senha da sua conta no MoneyManager. Para criar uma nova senha, use o link abaixo:</p>
                    <p><a href="{{link}}">Criar nova senha</a></p>
                    <p>Se o link não abrir, copie e cole este endereço no navegador: {{link}}</p>
                    <p>O link vale por {{validade}} e só pode ser usado uma vez. Se você não pediu a redefinição, ignore este e-mail: sua senha continua a mesma.</p>
                    """,
                DefaultText:
                    """
                    Olá, {{nome}}!

                    Recebemos um pedido para redefinir a senha da sua conta no MoneyManager. Para criar uma nova senha, abra o link abaixo:

                    {{link}}

                    O link vale por {{validade}} e só pode ser usado uma vez. Se você não pediu a redefinição, ignore este e-mail: sua senha continua a mesma.
                    """,
                SampleValues: new Dictionary<string, string>
                {
                    [Name] = "Maria",
                    [Link] = "https://moneymanager.com.br/reset-password?token=exemplo",
                    [Validity] = "1 hora",
                }),

            [EmailType.PasswordChanged] = new(
                EmailType.PasswordChanged,
                "Aviso de senha alterada",
                AllowedPlaceholders: [Name, Email],
                RequiredPlaceholders: [],
                DefaultSubject: "Sua senha do MoneyManager foi alterada",
                DefaultMarkdown:
                    """
                    Olá, {{nome}}!

                    A senha da conta **{{email}}** no MoneyManager acabou de ser alterada.

                    Se foi você, não precisa fazer nada. Se não foi, use "Esqueci minha senha" na tela de entrada para criar uma nova senha e proteger sua conta.
                    """,
                DefaultHtml:
                    """
                    <p>Olá, {{nome}}!</p>
                    <p>A senha da conta <strong>{{email}}</strong> no MoneyManager acabou de ser alterada.</p>
                    <p>Se foi você, não precisa fazer nada. Se não foi, use &quot;Esqueci minha senha&quot; na tela de entrada para criar uma nova senha e proteger sua conta.</p>
                    """,
                DefaultText:
                    """
                    Olá, {{nome}}!

                    A senha da conta {{email}} no MoneyManager acabou de ser alterada.

                    Se foi você, não precisa fazer nada. Se não foi, use "Esqueci minha senha" na tela de entrada para criar uma nova senha e proteger sua conta.
                    """,
                SampleValues: new Dictionary<string, string>
                {
                    [Name] = "Maria",
                    [Email] = "maria@exemplo.com",
                }),

            [EmailType.EmailChangedNotice] = new(
                EmailType.EmailChangedNotice,
                "Aviso de troca de e-mail",
                AllowedPlaceholders: [Name, Email],
                RequiredPlaceholders: [],
                DefaultSubject: "O e-mail da sua conta MoneyManager foi alterado",
                DefaultMarkdown:
                    """
                    Olá, {{nome}}!

                    O e-mail da sua conta no MoneyManager deixou de ser **{{email}}**. A partir de agora, os avisos da conta vão para o novo endereço cadastrado.

                    Se você não fez essa alteração, entre na sua conta e corrija o e-mail no perfil o quanto antes.
                    """,
                DefaultHtml:
                    """
                    <p>Olá, {{nome}}!</p>
                    <p>O e-mail da sua conta no MoneyManager deixou de ser <strong>{{email}}</strong>. A partir de agora, os avisos da conta vão para o novo endereço cadastrado.</p>
                    <p>Se você não fez essa alteração, entre na sua conta e corrija o e-mail no perfil o quanto antes.</p>
                    """,
                DefaultText:
                    """
                    Olá, {{nome}}!

                    O e-mail da sua conta no MoneyManager deixou de ser {{email}}. A partir de agora, os avisos da conta vão para o novo endereço cadastrado.

                    Se você não fez essa alteração, entre na sua conta e corrija o e-mail no perfil o quanto antes.
                    """,
                SampleValues: new Dictionary<string, string>
                {
                    [Name] = "Maria",
                    [Email] = "maria@exemplo.com",
                }),
        };

    // Escapa os caracteres especiais do HTML (< > & " ') e mantém os acentos legíveis
    private static readonly HtmlEncoder Encoder = HtmlEncoder.Create(UnicodeRanges.All);

    /// <summary>Escapa um valor para HTML (texto ou atributo entre aspas).</summary>
    public static string HtmlEncode(string value) => Encoder.Encode(value);

    /// <summary>Definições de todos os tipos, na ordem do enum.</summary>
    public static IReadOnlyList<EmailTypeDefinition> All { get; } =
        Enum.GetValues<EmailType>().Select(type => Definitions[type]).ToList();

    /// <summary>
    /// Tipo pelo nome (ex.: <c>EmailConfirmation</c>, sem diferenciar maiúsculas). Números e
    /// combinações de nomes não são aceitos.
    /// </summary>
    public static bool TryParseType(string? value, out EmailType type)
    {
        var name = Enum.GetNames<EmailType>()
            .FirstOrDefault(n => string.Equals(n, value?.Trim(), StringComparison.OrdinalIgnoreCase));

        type = name is null ? default : Enum.Parse<EmailType>(name);
        return name is not null;
    }

    /// <summary>
    /// Conteúdo usado no envio: o template gravado, ou o padrão do código quando não há template
    /// ou quando o gravado está incompleto (assunto, HTML ou texto vazios).
    /// </summary>
    public static EmailTemplateContent ContentOrDefault(EmailType type, EmailTemplate? stored)
        => stored is not null
            && !string.IsNullOrWhiteSpace(stored.Subject)
            && !string.IsNullOrWhiteSpace(stored.Html)
            && !string.IsNullOrWhiteSpace(stored.Text)
                ? new EmailTemplateContent(stored.Subject, stored.Html, stored.Text)
                : Get(type).DefaultContent;

    /// <summary>Template padrão do tipo, pronto para gravar (criação automática dos templates).</summary>
    public static EmailTemplate CreateDefaultTemplate(EmailType type, DateTime nowUtc)
    {
        var definition = Get(type);
        return new EmailTemplate
        {
            Type = type,
            Subject = definition.DefaultSubject,
            Markdown = definition.DefaultMarkdown,
            Html = definition.DefaultHtml,
            Text = definition.DefaultText,
            UpdatedAt = nowUtc,
            UpdatedBy = EmailTemplate.SystemUser,
        };
    }

    /// <summary>Definição do tipo; todo valor de <see cref="EmailType"/> tem uma.</summary>
    public static EmailTypeDefinition Get(EmailType type)
        => Definitions.TryGetValue(type, out var definition)
            ? definition
            : throw new ArgumentOutOfRangeException(nameof(type), type, "Tipo de e-mail sem definição no catálogo.");

    /// <summary>
    /// Envolve o conteúdo no layout fixo: cabeçalho com a marca e rodapé de mensagem automática.
    /// O assunto vai no <c>&lt;title&gt;</c> já escapado.
    /// </summary>
    public static string WrapHtml(string subject, string contentHtml) =>
        $"""
        <!DOCTYPE html>
        <html lang="pt-BR">
        <head>
        <meta charset="utf-8">
        <meta name="viewport" content="width=device-width, initial-scale=1">
        <title>{HtmlEncode(subject)}</title>
        </head>
        <body style="margin:0;padding:0;background-color:#f4f5f7;">
        <table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="background-color:#f4f5f7;padding:24px 0;">
        <tr><td align="center">
        <table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="max-width:560px;background-color:#ffffff;border-radius:8px;font-family:Arial,Helvetica,sans-serif;color:#1f2937;font-size:15px;line-height:1.6;">
        <tr><td style="padding:20px 32px;border-bottom:1px solid #e5e7eb;font-size:20px;font-weight:bold;color:#059669;">{BrandName}</td></tr>
        <tr><td style="padding:24px 32px;">
        {contentHtml}
        </td></tr>
        <tr><td style="padding:16px 32px;border-top:1px solid #e5e7eb;font-size:12px;color:#6b7280;">{HtmlEncode(FooterText)}</td></tr>
        </table>
        </td></tr>
        </table>
        </body>
        </html>
        """;

    /// <summary>Envolve o texto puro com a marca no topo e o rodapé de mensagem automática.</summary>
    public static string WrapText(string contentText) =>
        $"{BrandName}\n\n{contentText.Trim()}\n\n--\n{FooterText}\n";
}
