namespace MoneyManager.Application.DTOs.Request;

/// <summary>
/// Período das métricas do assistente no Backoffice (query string), em datas de Brasília, com os
/// dois dias incluídos. Sem datas: os últimos 30 dias até hoje.
/// </summary>
public class AssistantMetricsRequestDto
{
    public DateOnly? From { get; set; }

    public DateOnly? To { get; set; }

    /// <summary><c>day</c> (padrão) ou <c>week</c>: agrupamento das séries dos gráficos.</summary>
    public string? Granularity { get; set; }
}

/// <summary>
/// Filtros do explorador de respostas do assistente (query string). Datas de Brasília, com os dois
/// dias incluídos; os filtros se combinam.
/// </summary>
public class AssistantAdminMessageListRequestDto
{
    /// <summary><c>up</c>, <c>down</c> ou <c>none</c> (sem avaliação).</summary>
    public string? Rating { get; set; }

    /// <summary><c>Ok</c>, <c>Refused</c>, <c>Error</c> ou <c>Timeout</c>.</summary>
    public string? Status { get; set; }

    /// <summary>Nome de uma ferramenta chamada na resposta (ex.: <c>buscar_transacoes</c>).</summary>
    public string? Tool { get; set; }

    public string? UserId { get; set; }
    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }
    public int Page { get; set; } = 1;

    /// <summary>De 1 a 100; padrão 20.</summary>
    public int PageSize { get; set; } = 20;
}
