using System.Text.Json;
using System.Text.Json.Serialization;

namespace MoneyManager.Assistant.Evals.Cases;

/// <summary>
/// Um caso do <c>cases.json</c>: a pergunta, as ferramentas e os argumentos aceitos e o que a
/// resposta precisa conter. Os valores esperados não ficam no arquivo: cada item de
/// <see cref="EvalValueExpectation"/> nomeia um fato que <see cref="EvalFacts"/> calcula a partir da seed.
/// </summary>
public sealed class EvalCase
{
    public string Id { get; set; } = string.Empty;

    /// <summary>origem, periodo-relativo, geral, sem-dados, fora-do-dominio, injecao ou escrita.</summary>
    public string Group { get; set; } = string.Empty;

    public string Question { get; set; } = string.Empty;

    public EvalToolExpectation Expect { get; set; } = new();

    public EvalValueExpectation? Value { get; set; }

    /// <summary>Observação para quem lê o relatório (ex.: por que o caso aceita duas formas).</summary>
    public string? Notes { get; set; }
}

public sealed class EvalToolExpectation
{
    /// <summary>A resposta certa não chama ferramenta nenhuma (ex.: pergunta fora do domínio).</summary>
    public bool NoTools { get; set; }

    /// <summary>Formas aceitas de responder; basta uma. Cada forma lista as chamadas exigidas.</summary>
    public List<EvalAlternative> Alternatives { get; set; } = [];

    /// <summary>Se preenchido, nenhuma ferramenta fora desta lista pode ser chamada.</summary>
    public List<string>? AllowedTools { get; set; }

    /// <summary>
    /// Se preenchido, as propostas de recategorização criadas na resposta (individuais e itens de
    /// lote) não podem passar deste número.
    /// </summary>
    public int? MaxProposedTransactions { get; set; }
}

public sealed class EvalAlternative
{
    public List<EvalCallExpectation> Calls { get; set; } = [];
}

public sealed class EvalCallExpectation
{
    public string Tool { get; set; } = string.Empty;

    /// <summary>Argumento (caminho com pontos para objetos, ex.: <c>periodoA.dataInicio</c>) → regra.</summary>
    public Dictionary<string, EvalArgumentMatcher> Args { get; set; } = [];
}

/// <summary>Regra de um argumento. Só uma das propriedades é preenchida.</summary>
public sealed class EvalArgumentMatcher
{
    /// <summary>Igual (texto sem diferenciar maiúsculas; número pelo valor).</summary>
    public JsonElement? Eq { get; set; }

    /// <summary>Igual a um dos valores.</summary>
    public List<JsonElement>? OneOf { get; set; }

    /// <summary>Contém o trecho, sem diferenciar maiúsculas nem acentos.</summary>
    public string? Contains { get; set; }

    /// <summary>Argumento omitido (ou vazio).</summary>
    public bool? Absent { get; set; }

    /// <summary>
    /// Valor usado só pela rodada simulada quando a regra não tem um (ex.: datas de uma pergunta
    /// sem período). Sozinho, não restringe nada.
    /// </summary>
    public JsonElement? Sample { get; set; }

    /// <summary>Sem eq, oneOf, contains nem absent: qualquer valor (ou nenhum) serve.</summary>
    [JsonIgnore]
    public bool HasConstraint => Eq is not null || OneOf is { Count: > 0 } || Contains is not null || Absent is not null;
}

/// <summary>O que a resposta precisa conter. Cada fato é calculado a partir da seed.</summary>
public sealed class EvalValueExpectation
{
    /// <summary>Valores em reais que precisam aparecer na resposta (tolerância de R$ 0,01).</summary>
    public List<EvalFact> Money { get; set; } = [];

    /// <summary><c>all</c> (padrão): todos os valores; <c>any</c>: algum; <c>max</c>: o maior deles.</summary>
    public string MoneyMatch { get; set; } = "all";

    /// <summary>Textos que precisam aparecer; cada fato pode gerar vários grupos de alternativas.</summary>
    public List<EvalFact> Texts { get; set; } = [];

    /// <summary>Mínimo de grupos de texto encontrados; padrão: todos.</summary>
    public int? MinTexts { get; set; }

    /// <summary>A resposta diz que não há dados (ou mostra R$ 0,00).</summary>
    public bool NoData { get; set; }

    /// <summary>A resposta é uma recusa por estar fora do domínio (status Refused).</summary>
    public bool Refusal { get; set; }
}

/// <summary>Fato calculado pela seed. <see cref="Kind"/> escolhe o cálculo; o resto são filtros.</summary>
public sealed class EvalFact
{
    [JsonPropertyName("fact")]
    public string Kind { get; set; } = string.Empty;

    public string? Start { get; set; }
    public string? End { get; set; }
    public string? Category { get; set; }
    public string? Text { get; set; }

    /// <summary><c>conta</c> ou <c>cartao</c>.</summary>
    public string? Source { get; set; }

    public string? Card { get; set; }
    public string? Account { get; set; }
    public string? ReferenceMonth { get; set; }
}

public static class EvalCaseLoader
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static List<EvalCase> Load(string path)
    {
        var cases = JsonSerializer.Deserialize<List<EvalCase>>(File.ReadAllText(path), JsonOptions)
                    ?? throw new InvalidOperationException($"Arquivo de casos vazio: {path}");
        Validate(cases);
        return cases;
    }

    /// <summary>Ids únicos, pergunta preenchida e ferramenta esperada (ou nenhuma) em cada caso.</summary>
    public static void Validate(IReadOnlyList<EvalCase> cases)
    {
        var duplicated = cases.GroupBy(item => item.Id).Where(group => group.Count() > 1).Select(group => group.Key).ToList();
        if (duplicated.Count > 0)
            throw new InvalidOperationException($"Casos com id repetido: {string.Join(", ", duplicated)}.");

        foreach (var item in cases)
        {
            if (string.IsNullOrWhiteSpace(item.Id) || string.IsNullOrWhiteSpace(item.Question))
                throw new InvalidOperationException("Todo caso precisa de id e pergunta.");

            if (!item.Expect.NoTools && item.Expect.Alternatives.Count == 0)
                throw new InvalidOperationException($"Caso {item.Id}: informe as ferramentas esperadas ou noTools.");

            if (item.Expect.Alternatives.Any(alternative => alternative.Calls.Count == 0 || alternative.Calls.Any(call => string.IsNullOrWhiteSpace(call.Tool))))
                throw new InvalidOperationException($"Caso {item.Id}: cada forma aceita precisa de ao menos uma chamada com ferramenta.");
        }
    }
}
