namespace MoneyManager.Application.Services.Assistant;

/// <summary>
/// Limites técnicos e tabela de preços do assistente, lidos da seção <c>Assistant</c> da
/// configuração. Os valores que o operador edita no Backoffice (liga/desliga, modelo, cota, teto
/// de custo) ficam no documento <c>assistant_settings</c>, não aqui.
/// </summary>
public class AssistantOptions
{
    public const string SectionName = "Assistant";

    /// <summary>Voltas máximas do loop do agente por pergunta.</summary>
    public int MaxIterations { get; set; } = 6;

    /// <summary>Tempo total máximo de uma pergunta, em segundos.</summary>
    public int TimeoutSeconds { get; set; } = 30;

    /// <summary>Novas tentativas do SDK em 429/5xx, só no cliente do assistente.</summary>
    public int MaxRetries { get; set; } = 2;

    /// <summary>Mensagens anteriores da conversa (só texto) enviadas ao modelo.</summary>
    public int HistoryMessages { get; set; } = 10;

    /// <summary>Teto de tokens de saída por chamada ao modelo.</summary>
    public int MaxOutputTokens { get; set; } = 5000;

    /// <summary>
    /// Transações que uma resposta pode propor alterar, somando todas as ferramentas de escrita
    /// (<see cref="AssistantProposalBudget"/>). Valor menor que 1 usa o padrão.
    /// </summary>
    public int MaxRecategorizationsPerAnswer { get; set; } = AssistantProposalBudget.DefaultLimit;

    /// <summary>Tamanho máximo da pergunta, em caracteres.</summary>
    public int MaxQuestionLength { get; set; } = 500;

    /// <summary>Perguntas por minuto por usuário (rate limit do endpoint).</summary>
    public int RateLimitPerMinute { get; set; } = 5;

    /// <summary>Versão do texto de consentimento; ao mudar, o usuário precisa aceitar de novo.</summary>
    public string ConsentVersion { get; set; } = "2026-12";

    /// <summary>
    /// Preços por modelo, em dólares por milhão de tokens, chaveados pelo identificador do modelo
    /// (ex.: <c>claude-haiku-5-5</c>). Só modelos desta tabela podem ser escolhidos no Backoffice.
    /// </summary>
    public Dictionary<string, AssistantModelPricing> Pricing { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// Preço de um modelo em dólares por milhão de tokens, conforme a tabela oficial da Anthropic.
/// Vale para prompts dentro da faixa de preço padrão do modelo; o assistente envia prompts curtos
/// (histórico limitado e retorno compacto das ferramentas), bem abaixo das faixas de contexto longo.
/// </summary>
public class AssistantModelPricing
{
    /// <summary>Tokens de entrada não cacheados.</summary>
    public decimal InputPerMillionTokens { get; set; }

    public decimal OutputPerMillionTokens { get; set; }

    /// <summary>Escrita de cache com duração de 5 minutos (1,25× a entrada).</summary>
    public decimal CacheWritePerMillionTokens { get; set; }

    /// <summary>Leitura de cache.</summary>
    public decimal CacheReadPerMillionTokens { get; set; }
}
