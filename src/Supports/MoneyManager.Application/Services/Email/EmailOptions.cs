namespace MoneyManager.Application.Services.Email;

/// <summary>
/// Configuração do envio de e-mail (seção <c>Email</c>), usada pelo Worker (provedor e remetente) e
/// pela API Operacional (URLs do Web e da API para montar os links). A chave do Resend vem só da variável de
/// ambiente <c>Email__ResendApiKey</c>.
/// </summary>
public sealed class EmailOptions
{
    public const string SectionName = "Email";

    public const string LogProvider = "Log";
    public const string ResendProvider = "Resend";

    /// <summary><c>Log</c> (padrão: nada é enviado, só registrado no log) ou <c>Resend</c>.</summary>
    public string Provider { get; set; } = LogProvider;

    /// <summary>Chave da API do Resend; obrigatória com o provedor Resend.</summary>
    public string? ResendApiKey { get; set; }

    /// <summary>Endereço do remetente, no domínio verificado no Resend.</summary>
    public string FromAddress { get; set; } = "nao-responder@moneymanager.com.br";

    /// <summary>Nome exibido do remetente.</summary>
    public string FromName { get; set; } = "MoneyManager";

    /// <summary>URL base do Web, sem barra no fim, usada para montar os links dos e-mails.</summary>
    public string WebBaseUrl { get; set; } = "http://localhost:3000";

    /// <summary>
    /// URL pública da API Operacional, sem barra no fim, usada no cancelamento em um clique do
    /// cabeçalho <c>List-Unsubscribe</c> dos lembretes de ausência (variável <c>Email__ApiBaseUrl</c>).
    /// </summary>
    public string ApiBaseUrl { get; set; } = "http://localhost:5000";

    public bool UsesResend => string.Equals(Provider, ResendProvider, StringComparison.OrdinalIgnoreCase);

    public bool UsesLog => string.Equals(Provider, LogProvider, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Problemas da configuração, para impedir a subida do Worker com o envio quebrado. A chave
    /// com placeholder (<c>${Email__ResendApiKey}</c>) conta como ausente.
    /// </summary>
    public IReadOnlyList<string> GetValidationErrors()
    {
        var errors = new List<string>();

        if (!UsesLog && !UsesResend)
            errors.Add($"{SectionName}:Provider deve ser '{LogProvider}' ou '{ResendProvider}'.");

        if (UsesResend && (string.IsNullOrWhiteSpace(ResendApiKey) || ResendApiKey.TrimStart().StartsWith("${", StringComparison.Ordinal)))
            errors.Add($"{SectionName}:ResendApiKey é obrigatória com o provedor Resend (variável Email__ResendApiKey).");

        if (string.IsNullOrWhiteSpace(FromAddress) || !FromAddress.Contains('@'))
            errors.Add($"{SectionName}:FromAddress deve ser um endereço de e-mail.");

        if (!IsHttpUrl(WebBaseUrl))
            errors.Add($"{SectionName}:WebBaseUrl deve ser uma URL http(s) absoluta.");

        if (!IsHttpUrl(ApiBaseUrl))
            errors.Add($"{SectionName}:ApiBaseUrl deve ser uma URL http(s) absoluta.");

        return errors;
    }

    private static bool IsHttpUrl(string? value)
        => Uri.TryCreate(value, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
}
