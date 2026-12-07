namespace MoneyManager.Domain.Exceptions;

/// <summary>
/// Link com token recusado. Respondida com 400 pelo <c>ExceptionHandlingMiddleware</c>, com o
/// <see cref="Code"/> no corpo para o Web mostrar a mensagem certa.
/// </summary>
public class UserTokenException : Exception
{
    /// <summary>Token desconhecido, de outra finalidade ou substituído por um mais novo.</summary>
    public const string InvalidCode = "token_invalid";

    /// <summary>Token vencido.</summary>
    public const string ExpiredCode = "token_expired";

    /// <summary>Token já usado.</summary>
    public const string UsedCode = "token_used";

    /// <summary>Token emitido para um endereço que não é mais o e-mail da conta.</summary>
    public const string EmailMismatchCode = "token_email_mismatch";

    private UserTokenException(string code, string message) : base(message)
    {
        Code = code;
    }

    public string Code { get; }

    public static UserTokenException Invalid() =>
        new(InvalidCode, "Este link é inválido ou foi substituído por um mais recente.");

    public static UserTokenException Expired() =>
        new(ExpiredCode, "Este link expirou.");

    public static UserTokenException Used() =>
        new(UsedCode, "Este link já foi usado.");

    public static UserTokenException EmailMismatch() =>
        new(EmailMismatchCode, "Este link foi enviado para um endereço que não é mais o e-mail da conta.");
}
