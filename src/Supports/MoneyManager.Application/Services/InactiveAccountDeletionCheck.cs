using MongoDB.Bson;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Interfaces;

namespace MoneyManager.Application.Services;

/// <summary>
/// Situação de uma conta para a exclusão por inatividade, com o usuário e o controle de avisos
/// carregados para a verificação. Usuário e controle são nulos quando não existem.
/// </summary>
public sealed record InactiveAccountDeletionCheckResult(
    User? User,
    UserInactivityNotice? Notice,
    InactiveAccountDeletionDecision Decision);

/// <summary>
/// Carrega pelo <see cref="IUnitOfWork"/> o que a <see cref="InactiveAccountDeletionPolicy"/> precisa
/// (usuário, presença, controle de avisos, assinatura e, sem outra referência, o marco da presença em
/// produção) e aplica a regra. Usado pelo detalhe do Backoffice e de novo pelo Worker, antes de apagar,
/// para que os dois decidam igual.
/// </summary>
public static class InactiveAccountDeletionCheck
{
    public static async Task<InactiveAccountDeletionCheckResult> LoadAsync(
        IUnitOfWork unitOfWork, string userId, DateTime nowUtc)
    {
        // ID fora do formato do MongoDB não corresponde a nenhum usuário
        if (string.IsNullOrWhiteSpace(userId) || !ObjectId.TryParse(userId, out _))
            return NotFound();

        var user = await unitOfWork.Users.GetByIdAsync(userId);
        if (user is null || user.IsDeleted)
            return NotFound();

        var presence = (await unitOfWork.UserPresences.GetByUserIdAsync(userId)).FirstOrDefault();
        var notice = (await unitOfWork.UserInactivityNotices.GetByUserIdAsync(userId)).FirstOrDefault();
        var subscription = await unitOfWork.Subscriptions.GetByUserIdAsync(userId);

        // O marco da presença em produção só é consultado quando não há outra referência
        DateTime? fallback = presence is null && notice is null
            ? await unitOfWork.UserPresences.GetOldestPresenceCreatedAtAsync()
            : null;
        var reference = InactiveAccountDeletionPolicy.ResolveReference(presence, notice, fallback);

        var decision = InactiveAccountDeletionPolicy.Evaluate(user, reference, notice, subscription, nowUtc);
        return new InactiveAccountDeletionCheckResult(user, notice, decision);
    }

    private static InactiveAccountDeletionCheckResult NotFound()
        => new(null, null, new InactiveAccountDeletionDecision(InactiveAccountDeletionEligibility.UserNotFound, null));
}
