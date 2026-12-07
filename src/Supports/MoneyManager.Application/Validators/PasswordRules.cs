using FluentValidation;

namespace MoneyManager.Application.Validators;

/// <summary>
/// Regras de senha nova, as mesmas do Web (<c>newPasswordRules</c> em <c>lib/validators.ts</c>):
/// cadastro, troca de senha no perfil e redefinição pelo link de recuperação.
/// </summary>
public static class PasswordRules
{
    public const int MinimumLength = 12;

    /// <summary>
    /// Tamanho mínimo, letra maiúscula, número e caractere especial. A regra de obrigatoriedade
    /// (<c>NotEmpty</c>) fica em cada validador, com a mensagem do campo.
    /// </summary>
    public static IRuleBuilderOptions<T, string> MustBeStrongPassword<T>(this IRuleBuilder<T, string> rule)
        => rule
            .MinimumLength(MinimumLength).WithMessage($"A senha deve ter pelo menos {MinimumLength} caracteres")
            .Matches("[A-Z]").WithMessage("A senha deve ter pelo menos uma letra maiúscula")
            .Matches("[0-9]").WithMessage("A senha deve ter pelo menos um número")
            .Matches("[^a-zA-Z0-9]").WithMessage("A senha deve ter pelo menos um caractere especial");
}
