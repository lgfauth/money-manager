namespace MoneyManager.Presentation.Middlewares;

/// <summary>
/// Libera a ação mesmo para quem está bloqueado por não confirmar o e-mail no prazo
/// (<see cref="EmailConfirmationEnforcementMiddleware"/>): só o necessário para sair da situação —
/// sessão, reenvio e confirmação, troca de e-mail no perfil e exclusão de conta (LGPD).
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, Inherited = true, AllowMultiple = false)]
public sealed class AllowUnconfirmedEmailAttribute : Attribute
{
}
