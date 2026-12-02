namespace MoneyManager.Application.DTOs.Response;

/// <summary>Período em datas de Brasília, com os dois dias incluídos.</summary>
public class AssistantMetricsPeriodDto
{
    public DateOnly From { get; set; }
    public DateOnly To { get; set; }
}

/// <summary>
/// KPIs do assistente num período. Taxas de 0 a 1; nulas quando não há base (ex.: satisfação sem
/// nenhuma avaliação), para a tela mostrar "—" em vez de 0%.
/// </summary>
public class AssistantKpisDto
{
    /// <summary>Perguntas: mensagens do usuário criadas no período.</summary>
    public int Questions { get; set; }

    /// <summary>Usuários distintos com pelo menos uma pergunta.</summary>
    public int ActiveUsers { get; set; }

    /// <summary>Respostas do assistente gravadas no período (inclusive com erro).</summary>
    public int Answers { get; set; }

    public int RatedAnswers { get; set; }
    public int ThumbsUp { get; set; }
    public int ThumbsDown { get; set; }

    /// <summary>👍 / (👍 + 👎).</summary>
    public double? Satisfaction { get; set; }

    /// <summary>Respostas avaliadas / respostas.</summary>
    public double? RatedRate { get; set; }

    /// <summary>Perguntas com status Error ou Timeout.</summary>
    public int Errors { get; set; }

    /// <summary>Perguntas com erro ou tempo esgotado / perguntas.</summary>
    public double? ErrorRate { get; set; }

    /// <summary>Percentis (posição mais próxima) de <c>LatencyMs</c> das respostas.</summary>
    public long? LatencyP50Ms { get; set; }
    public long? LatencyP95Ms { get; set; }

    public decimal TotalCostUsd { get; set; }

    /// <summary>Custo total / perguntas.</summary>
    public decimal? AverageCostUsd { get; set; }

    /// <summary>Média de voltas do loop por resposta.</summary>
    public double? AverageIterations { get; set; }
}

/// <summary>Um ponto das séries: um dia ou uma semana (começando na segunda-feira) de Brasília.</summary>
public class AssistantMetricsPointDto
{
    /// <summary>Primeiro dia do ponto dentro do período.</summary>
    public DateOnly Date { get; set; }

    public int Questions { get; set; }
    public int ActiveUsers { get; set; }
    public int Errors { get; set; }
    public int ThumbsUp { get; set; }
    public int ThumbsDown { get; set; }
    public double? Satisfaction { get; set; }
    public decimal CostUsd { get; set; }
}

/// <summary>Satisfação das respostas de uma versão do prompt.</summary>
public class AssistantPromptSatisfactionDto
{
    public int? PromptVersion { get; set; }
    public int Answers { get; set; }
    public int ThumbsUp { get; set; }
    public int ThumbsDown { get; set; }
    public double? Satisfaction { get; set; }
}

/// <summary>👎 com comentário, para a lista do Dashboard (sem o texto da pergunta nem da resposta).</summary>
public class AssistantNegativeFeedbackDto
{
    public string MessageId { get; set; } = string.Empty;
    public string ConversationId { get; set; } = string.Empty;
    public DateTime AnsweredAt { get; set; }
    public DateTime RatedAt { get; set; }
    public string? Reason { get; set; }
    public string Comment { get; set; } = string.Empty;
    public int? PromptVersion { get; set; }
}

/// <summary>Alerta do Dashboard: <c>cost_cap_reached</c> ou <c>error_rate_high</c>.</summary>
public class AssistantAlertDto
{
    public string Code { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
}

/// <summary>Situação de hoje e do mês, base dos alertas; não depende do período escolhido.</summary>
public class AssistantMetricsStatusDto
{
    public decimal MonthCostUsd { get; set; }
    public decimal MonthlyCostCapUsd { get; set; }
    public int TodayQuestions { get; set; }
    public int TodayErrors { get; set; }
    public int ErrorAlertThresholdPercent { get; set; }
}

/// <summary>Dashboard do assistente: KPIs com o período anterior de mesmo tamanho, séries e alertas.</summary>
public class AssistantMetricsResponseDto
{
    public AssistantMetricsPeriodDto Period { get; set; } = new();
    public AssistantMetricsPeriodDto PreviousPeriod { get; set; } = new();
    public string Granularity { get; set; } = "day";
    public AssistantKpisDto Current { get; set; } = new();
    public AssistantKpisDto Previous { get; set; } = new();
    public List<AssistantMetricsPointDto> Series { get; set; } = [];
    public List<AssistantPromptSatisfactionDto> ByPromptVersion { get; set; } = [];
    public List<AssistantNegativeFeedbackDto> RecentNegativeFeedback { get; set; } = [];
    public AssistantMetricsStatusDto Status { get; set; } = new();
    public List<AssistantAlertDto> Alerts { get; set; } = [];

    /// <summary>Verdadeiro quando o período passou do limite de mensagens lidas e os números estão incompletos.</summary>
    public bool IsTruncated { get; set; }
}

/// <summary>Uso de uma ferramenta pelas respostas do período.</summary>
public class AssistantToolMetricsDto
{
    public string ToolName { get; set; } = string.Empty;
    public int Calls { get; set; }
    public int Errors { get; set; }
    public double? ErrorRate { get; set; }
    public double? AverageDurationMs { get; set; }

    /// <summary>Respostas que usaram a ferramenta ao menos uma vez.</summary>
    public int Answers { get; set; }

    public int ThumbsUp { get; set; }
    public int ThumbsDown { get; set; }

    /// <summary>Satisfação das respostas que usaram a ferramenta.</summary>
    public double? Satisfaction { get; set; }
}

public class AssistantToolMetricsResponseDto
{
    public AssistantMetricsPeriodDto Period { get; set; } = new();
    public List<AssistantToolMetricsDto> Tools { get; set; } = [];
    public bool IsTruncated { get; set; }
}

/// <summary>Resposta na lista do explorador, sem o texto da pergunta nem da resposta.</summary>
public class AssistantAdminMessageItemDto
{
    public string Id { get; set; } = string.Empty;
    public string ConversationId { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public string UserId { get; set; } = string.Empty;

    /// <summary>E-mail mascarado (<c>lu***@gmail.com</c>); nulo se o usuário não existir mais.</summary>
    public string? MaskedEmail { get; set; }

    public string Status { get; set; } = string.Empty;
    public string? ErrorCode { get; set; }

    /// <summary><c>up</c>, <c>down</c> ou nulo.</summary>
    public string? Rating { get; set; }

    public string? FeedbackReason { get; set; }
    public List<string> Tools { get; set; } = [];
    public decimal? CostUsd { get; set; }
    public long LatencyMs { get; set; }
    public int Iterations { get; set; }
    public int? PromptVersion { get; set; }
    public string? Model { get; set; }
}

/// <summary>Chamada de ferramenta no detalhe: argumentos, resumo do resultado, duração e erro.</summary>
public class AssistantAdminToolCallDto
{
    public string Name { get; set; } = string.Empty;
    public string ArgumentsJson { get; set; } = "{}";
    public string ResultSummary { get; set; } = string.Empty;
    public bool IsSuccess { get; set; }
    public string? ErrorCode { get; set; }
    public long DurationMs { get; set; }
}

/// <summary>Avaliação no detalhe, com o comentário.</summary>
public class AssistantAdminFeedbackDto
{
    public string Rating { get; set; } = string.Empty;
    public string? Reason { get; set; }
    public string? Comment { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

/// <summary>Detalhe de uma resposta, com conteúdo. Abrir gera registro de auditoria.</summary>
public class AssistantAdminMessageDetailDto
{
    public string Id { get; set; } = string.Empty;
    public string ConversationId { get; set; } = string.Empty;
    public string UserId { get; set; } = string.Empty;
    public string? MaskedEmail { get; set; }

    /// <summary>Pergunta que originou a resposta; nula se não for encontrada.</summary>
    public string? Question { get; set; }

    public DateTime? QuestionAt { get; set; }
    public string Answer { get; set; } = string.Empty;
    public DateTime AnsweredAt { get; set; }
    public string Status { get; set; } = string.Empty;
    public string? ErrorCode { get; set; }
    public List<AssistantAdminToolCallDto> ToolCalls { get; set; } = [];
    public string? Model { get; set; }
    public int? PromptVersion { get; set; }
    public long InputTokens { get; set; }
    public long OutputTokens { get; set; }
    public long CacheCreationInputTokens { get; set; }
    public long CacheReadInputTokens { get; set; }
    public decimal? CostUsd { get; set; }
    public long LatencyMs { get; set; }
    public int Iterations { get; set; }
    public AssistantAdminFeedbackDto? Feedback { get; set; }
}
