namespace MoneyManager.Application.DTOs.Response;

/// <summary>Uso de um usuário no Backoffice. Sem presença, contadores e datas de acesso ficam vazios.</summary>
public class UserActivityItemResponseDto
{
    public string UserId { get; set; } = string.Empty;

    /// <summary>Nome completo ou, se vazio, o nome do cadastro.</summary>
    public string DisplayName { get; set; } = string.Empty;

    public string Email { get; set; } = string.Empty;
    public DateTime UserCreatedAt { get; set; }

    /// <summary>Plano (<c>Free</c> ou <c>Premium</c>), status e se o premium está ativo, como na tela de assinaturas.</summary>
    public string Plan { get; set; } = string.Empty;
    public string SubscriptionStatus { get; set; } = string.Empty;
    public bool IsPremiumActive { get; set; }

    /// <summary>Falso quando o usuário não tem registro de presença.</summary>
    public bool HasPresence { get; set; }

    public int? LoginCount { get; set; }
    public int? ActiveDaysCount { get; set; }
    public DateTime? FirstLoginAt { get; set; }
    public DateTime? LastLoginAt { get; set; }
    public DateTime? LastAccessAt { get; set; }

    /// <summary><c>Mobile</c>, <c>Desktop</c> ou <c>Unknown</c>.</summary>
    public string? LastPlatform { get; set; }

    /// <summary>Dias completos (períodos de 24 h) desde o último acesso, no momento da consulta.</summary>
    public int? DaysWithoutAccess { get; set; }

    /// <summary>Lembrete de ausência do ciclo atual (especificação 014); vazio se não houve.</summary>
    public DateTime? ReminderSentAt { get; set; }

    /// <summary>Aviso final de ausência do ciclo atual; vazio se não houve.</summary>
    public DateTime? FinalNoticeSentAt { get; set; }

    /// <summary>A partir de quando a conta pode ser excluída (data do aviso final + prazo, a mesma do e-mail).</summary>
    public DateTime? DeletionEligibleAt { get; set; }

    /// <summary>Desde quando a pessoa desativou os lembretes de ausência; vazio se estão ativos.</summary>
    public DateTime? InactivityRemindersDisabledAt { get; set; }

    /// <summary>
    /// Situação para a exclusão por inatividade (especificação 015), no momento da consulta:
    /// <c>Eligible</c>, <c>PremiumActive</c>, <c>ReturnedAfterNotice</c>, <c>FinalNoticeNotSent</c>
    /// ou <c>GracePeriodNotOver</c> (com a data em <see cref="DeletionEligibleAt"/>).
    /// </summary>
    public string DeletionEligibility { get; set; } = string.Empty;

    /// <summary>Pedido de exclusão mais recente do usuário; nulo se nunca houve.</summary>
    public UserActivityDeletionRequestStatusResponseDto? DeletionRequestStatus { get; set; }
}

/// <summary>
/// Situação do pedido de exclusão por inatividade mais recente (especificação 015): em andamento
/// (<c>Pending</c> ou <c>Processing</c>), <c>Completed</c>, <c>Cancelled</c> (com o código da regra) ou
/// <c>Failed</c> (com o tipo do erro). Sem o motivo informado pelo admin.
/// </summary>
public class UserActivityDeletionRequestStatusResponseDto
{
    public string Status { get; set; } = string.Empty;
    public DateTime RequestedAt { get; set; }
    public DateTime? FinishedAt { get; set; }

    /// <summary>Código da regra que cancelou o pedido (ex.: <c>ReturnedAfterNotice</c>).</summary>
    public string? CancelReason { get; set; }

    /// <summary>Tipo do erro que fez o pedido falhar.</summary>
    public string? ErrorType { get; set; }
}

/// <summary>Resumo da página de uso; considera a busca, mas não a faixa.</summary>
public class UserActivitySummaryResponseDto
{
    public int TotalUsers { get; set; }
    public int AccessedLast7Days { get; set; }
    public int AccessedLast30Days { get; set; }
    public int WithoutAccessOver45Days { get; set; }
    public int WithoutAccessOver60Days { get; set; }
    public int WithoutRecord { get; set; }
}

/// <summary>Página da listagem de uso, com o resumo e a data a partir da qual a presença é registrada.</summary>
public class UserActivityListResponseDto : PagedResultDto<UserActivityItemResponseDto>
{
    public UserActivitySummaryResponseDto Summary { get; set; } = new();

    /// <summary>
    /// Criação do registro de presença mais antigo da base, para exibir "Sem registro desde
    /// DD/MM/AAAA"; vazio se ainda não houver nenhum registro.
    /// </summary>
    public DateTime? NoRecordSince { get; set; }
}
