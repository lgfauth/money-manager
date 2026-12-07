namespace MoneyManager.Application.Services.Email;

/// <summary>Mascara um endereço de e-mail para registros (ex.: <c>maria@exemplo.com</c> → <c>m***@exemplo.com</c>).</summary>
public static class EmailAddressMask
{
    public static string Mask(string? email)
    {
        if (string.IsNullOrWhiteSpace(email))
            return string.Empty;

        var trimmed = email.Trim();
        var at = trimmed.LastIndexOf('@');
        if (at <= 0)
            return "***";

        return $"{trimmed[0]}***{trimmed[at..]}";
    }
}
