using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;

namespace MoneyManager.Domain.Interfaces;

public interface IUserPresenceRepository : IRepository<UserPresence>
{
    /// <summary>
    /// Registra um login com e-mail e senha em um único upsert atômico: incrementa o contador de
    /// logins, atualiza último login, último acesso e plataforma e conta o dia se ele mudou.
    /// </summary>
    /// <param name="activeDay">Dia do acesso no horário de Brasília, no formato AAAA-MM-DD.</param>
    Task RecordLoginAsync(string userId, DateTime accessedAtUtc, string activeDay, UserPlatform platform);

    /// <summary>
    /// Registra uma renovação de sessão em um único upsert atômico: atualiza último acesso e
    /// plataforma e conta o dia se ele mudou, sem alterar o contador nem a data de login.
    /// </summary>
    /// <param name="activeDay">Dia do acesso no horário de Brasília, no formato AAAA-MM-DD.</param>
    Task RecordSessionRefreshAsync(string userId, DateTime accessedAtUtc, string activeDay, UserPlatform platform);

    /// <summary>
    /// Uso dos usuários não excluídos para o Backoffice, em uma única consulta a partir de
    /// <c>users</c> com a presença de cada um: a página pedida (já filtrada e ordenada), o total
    /// filtrado e o resumo. O resumo considera a busca, mas não a faixa.
    /// </summary>
    Task<UserActivityAdminPage> GetUserActivityForAdminAsync(
        UserActivityAdminFilter filter, UserActivitySummaryLimits summaryLimits, int skip, int limit);

    /// <summary>Data de criação do registro de presença mais antigo da base, ou nula se não houver nenhum.</summary>
    Task<DateTime?> GetOldestPresenceCreatedAtAsync();
}

/// <summary>Faixa da listagem de uso; as datas são limites de <c>lastAccessAt</c> em UTC.</summary>
public sealed class UserActivityAdminFilter
{
    /// <summary>Só usuários sem documento de presença.</summary>
    public bool OnlyWithoutPresence { get; init; }

    /// <summary>
    /// Só usuários com o aviso final de ausência do ciclo atual enviado, pela data a partir da qual
    /// a conta pode ser excluída (especificação 014).
    /// </summary>
    public bool OnlyFinalNoticeSent { get; init; }

    /// <summary>Último acesso a partir deste instante (inclusivo); exige presença.</summary>
    public DateTime? LastAccessFromUtc { get; init; }

    /// <summary>Último acesso antes deste instante (exclusivo); exige presença.</summary>
    public DateTime? LastAccessBeforeUtc { get; init; }

    /// <summary>Parte do nome, do nome completo ou do e-mail, tratada como texto literal.</summary>
    public string? Search { get; init; }
}

/// <summary>Limites, em UTC, das contagens do resumo da página de uso.</summary>
public sealed class UserActivitySummaryLimits
{
    /// <summary>Acesso nos últimos 7 dias: último acesso a partir deste instante.</summary>
    public DateTime Last7DaysFromUtc { get; init; }

    /// <summary>Acesso nos últimos 30 dias: último acesso a partir deste instante.</summary>
    public DateTime Last30DaysFromUtc { get; init; }

    /// <summary>Mais de 45 dias sem acesso: último acesso antes deste instante.</summary>
    public DateTime Over45DaysBeforeUtc { get; init; }

    /// <summary>Mais de 60 dias sem acesso: último acesso antes deste instante.</summary>
    public DateTime Over60DaysBeforeUtc { get; init; }
}

/// <summary>Usuário da listagem de uso, só com os campos necessários, e a presença dele, se houver.</summary>
public sealed class UserActivityAdminRecord
{
    public string UserId { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string? FullName { get; init; }
    public string Email { get; init; } = string.Empty;
    public DateTime UserCreatedAt { get; init; }
    public UserPresence? Presence { get; init; }

    /// <summary>Lembrete de ausência do ciclo atual; vazio se não houve ou se é de um ciclo anterior.</summary>
    public DateTime? ReminderSentAt { get; init; }

    /// <summary>Aviso final de ausência do ciclo atual; vazio se não houve ou se é de um ciclo anterior.</summary>
    public DateTime? FinalNoticeSentAt { get; init; }

    /// <summary>A partir de quando a conta pode ser excluída, gravado com o aviso final do ciclo atual.</summary>
    public DateTime? DeletionEligibleAt { get; init; }

    /// <summary>Desde quando os lembretes de ausência estão desativados; vazio se estão ativos.</summary>
    public DateTime? InactivityRemindersDisabledAt { get; init; }

    /// <summary>
    /// Se há lembrete ou aviso final de um ciclo anterior, ou seja, a pessoa voltou a acessar depois
    /// dele (as datas antigas não são devolvidas).
    /// </summary>
    public bool NoticeFromPreviousCycle { get; init; }

    /// <summary>Pedido de exclusão por inatividade mais recente do usuário (especificação 015); nulo se não houver.</summary>
    public UserActivityDeletionRequestRecord? LatestDeletionRequest { get; init; }
}

/// <summary>Situação do pedido de exclusão mais recente de um usuário, sem o motivo do admin.</summary>
public sealed class UserActivityDeletionRequestRecord
{
    public InactiveAccountDeletionRequestStatus Status { get; init; }
    public DateTime RequestedAt { get; init; }
    public DateTime? FinishedAt { get; init; }

    /// <summary>Código da regra que cancelou o pedido.</summary>
    public string? CancelReason { get; init; }

    /// <summary>Tipo do erro que fez o pedido falhar.</summary>
    public string? ErrorType { get; init; }
}

/// <summary>Contagens do resumo da página de uso.</summary>
public sealed class UserActivityAdminSummary
{
    public long Total { get; init; }
    public long Last7Days { get; init; }
    public long Last30Days { get; init; }
    public long Over45Days { get; init; }
    public long Over60Days { get; init; }
    public long WithoutPresence { get; init; }
}

/// <summary>Página da listagem de uso, com o total filtrado e o resumo.</summary>
public sealed class UserActivityAdminPage
{
    public IReadOnlyList<UserActivityAdminRecord> Items { get; init; } = [];
    public long Total { get; init; }
    public UserActivityAdminSummary Summary { get; init; } = new();
}
