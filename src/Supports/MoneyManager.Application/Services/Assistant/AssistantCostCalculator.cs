namespace MoneyManager.Application.Services.Assistant;

/// <summary>
/// Tokens consumidos em uma resposta, somados em todas as chamadas ao modelo. Segue a semântica
/// do campo <c>usage</c> da API da Anthropic: <see cref="InputTokens"/> é só a parte não cacheada;
/// o total de entrada é a soma de <see cref="InputTokens"/>, <see cref="CacheCreationInputTokens"/>
/// e <see cref="CacheReadInputTokens"/>.
/// </summary>
public readonly record struct AssistantTokenUsage(
    long InputTokens,
    long OutputTokens,
    long CacheCreationInputTokens,
    long CacheReadInputTokens)
{
    public AssistantTokenUsage Add(AssistantTokenUsage other) => new(
        InputTokens + other.InputTokens,
        OutputTokens + other.OutputTokens,
        CacheCreationInputTokens + other.CacheCreationInputTokens,
        CacheReadInputTokens + other.CacheReadInputTokens);
}

public interface IAssistantCostCalculator
{
    /// <summary>Indica se o modelo tem preço na tabela da configuração.</summary>
    bool HasPricing(string model);

    /// <summary>
    /// Custo em dólares dos tokens consumidos, ou <c>null</c> quando o modelo não tem preço na
    /// tabela. Não lança exceção para modelo desconhecido: o custo fica sem valor e a resposta segue.
    /// </summary>
    decimal? CalculateCostUsd(string model, AssistantTokenUsage usage);
}

public class AssistantCostCalculator : IAssistantCostCalculator
{
    private const decimal TokensPerMillion = 1_000_000m;

    // Precisão suficiente para custos de frações de centavo por pergunta
    private const int CostDecimals = 8;

    private readonly IReadOnlyDictionary<string, AssistantModelPricing> _pricing;

    public AssistantCostCalculator(AssistantOptions options)
    {
        // Cópia sem diferenciar maiúsculas: o binder de configuração cria o dicionário com comparação exata
        _pricing = new Dictionary<string, AssistantModelPricing>(options.Pricing, StringComparer.OrdinalIgnoreCase);
    }

    public bool HasPricing(string model)
        => !string.IsNullOrWhiteSpace(model) && _pricing.ContainsKey(model);

    public decimal? CalculateCostUsd(string model, AssistantTokenUsage usage)
    {
        if (usage.InputTokens < 0 || usage.OutputTokens < 0
            || usage.CacheCreationInputTokens < 0 || usage.CacheReadInputTokens < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(usage), "Contagem de tokens não pode ser negativa.");
        }

        if (string.IsNullOrWhiteSpace(model) || !_pricing.TryGetValue(model, out var price))
        {
            return null;
        }

        var cost = (usage.InputTokens * price.InputPerMillionTokens
                    + usage.OutputTokens * price.OutputPerMillionTokens
                    + usage.CacheCreationInputTokens * price.CacheWritePerMillionTokens
                    + usage.CacheReadInputTokens * price.CacheReadPerMillionTokens)
                   / TokensPerMillion;

        return Math.Round(cost, CostDecimals, MidpointRounding.AwayFromZero);
    }
}
