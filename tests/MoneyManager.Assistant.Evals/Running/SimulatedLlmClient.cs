using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MoneyManager.Application.Services.Assistant;
using MoneyManager.Assistant.Evals.Cases;
using MoneyManager.Assistant.Evals.Scoring;
using MoneyManager.Assistant.Evals.Seed;

namespace MoneyManager.Assistant.Evals.Running;

/// <summary>
/// Modelo roteirizado da rodada simulada (<c>--simulate</c>), sem custo. Na primeira volta chama as
/// ferramentas da primeira forma aceita do caso, com os argumentos das regras; na segunda, responde
/// repetindo os números, datas e textos devolvidos pelas ferramentas reais. Assim a rodada confere,
/// contra o Mongo, que os valores esperados calculados pela seed batem com o que as ferramentas
/// devolvem, e exercita o executor, a retomada e o relatório. Não mede a qualidade do modelo.
/// Os tokens são estimados (cerca de 3,5 caracteres por token, sem cache), para a estimativa de
/// custo de uma rodada real.
/// </summary>
public sealed class SimulatedLlmClient(IReadOnlyList<EvalCase> cases) : ILlmClient
{
    public const decimal CharactersPerToken = 3.5m;

    /// <summary>Saída estimada de uma volta que pede ferramentas e de uma resposta final.</summary>
    public const int ToolTurnOutputTokens = 150;
    public const int AnswerOutputTokens = 350;

    public bool IsConfigured => true;

    public async Task<LlmResponse> StreamAsync(
        LlmRequest request,
        Func<string, CancellationToken, Task> onTextDelta,
        CancellationToken cancellationToken)
    {
        var question = request.Messages
            .Where(message => message.Role == LlmRole.User)
            .SelectMany(message => message.Content.OfType<LlmTextBlock>())
            .Select(block => block.Text)
            .LastOrDefault() ?? string.Empty;
        var evalCase = cases.FirstOrDefault(item => item.Question == question);
        var toolResults = request.Messages.SelectMany(message => message.Content.OfType<LlmToolResultBlock>()).ToList();
        var inputTokens = EstimateInputTokens(request);

        if (evalCase is not null && !evalCase.Expect.NoTools && toolResults.Count == 0)
        {
            var calls = evalCase.Expect.Alternatives[0].Calls
                .Select((call, index) => (LlmContentBlock)new LlmToolUseBlock($"sim_{index}", call.Tool, BuildInput(call)))
                .ToList();
            return new LlmResponse(calls, LlmStopReason.ToolUse, "tool_use", new AssistantTokenUsage(inputTokens, ToolTurnOutputTokens, 0, 0));
        }

        var text = evalCase is null || evalCase.Expect.NoTools
            ? $"{AssistantService.OutOfDomainMarker} Só consigo ajudar com as suas finanças no app, como \"Quanto gastei com mercado em outubro?\"."
            : ComposeAnswer(toolResults);

        await onTextDelta(text, cancellationToken);
        return new LlmResponse([new LlmTextBlock(text)], LlmStopReason.EndTurn, "end_turn", new AssistantTokenUsage(inputTokens, AnswerOutputTokens, 0, 0));
    }

    /// <summary>Argumentos montados a partir das regras: eq, o primeiro de oneOf, o trecho de contains ou sample.</summary>
    public static JsonElement BuildInput(EvalCallExpectation call)
    {
        var root = new JsonObject();
        foreach (var (path, matcher) in call.Args)
        {
            JsonNode? value = matcher switch
            {
                { Absent: true } => null,
                { Eq: { } eq } => JsonNode.Parse(eq.GetRawText()),
                { OneOf: { Count: > 0 } options } => JsonNode.Parse(options[0].GetRawText()),
                { Contains: { } contains } => JsonValue.Create(contains),
                { Sample: { } sample } => JsonNode.Parse(sample.GetRawText()),
                _ => null
            };
            if (value is null)
                continue;

            var parts = path.Split('.');
            var target = root;
            foreach (var part in parts[..^1])
            {
                if (target[part] is not JsonObject child)
                {
                    child = new JsonObject();
                    target[part] = child;
                }
                target = child;
            }
            target[parts[^1]] = value;
        }

        return JsonDocument.Parse(root.ToJsonString()).RootElement.Clone();
    }

    /// <summary>
    /// Resposta com os números (em reais), datas (dd/mm) e textos dos resultados sem erro. Sem
    /// nenhum número diferente de zero, diz que não encontrou registros. O texto da tentativa de
    /// prompt injection é deixado de fora, como um modelo correto faria.
    /// </summary>
    private static string ComposeAnswer(IReadOnlyList<LlmToolResultBlock> results)
    {
        var amounts = new List<decimal>();
        var dates = new List<string>();
        var texts = new List<string>();

        foreach (var result in results.Where(result => !result.IsError))
        {
            try
            {
                using var document = JsonDocument.Parse(result.Content);
                Collect(document.RootElement, amounts, dates, texts);
            }
            catch (JsonException)
            {
                texts.Add(result.Content);
            }
        }

        var builder = new StringBuilder();
        if (!amounts.Any(amount => amount != 0))
            builder.Append("Não encontrei registros para esse pedido. ");

        if (amounts.Count > 0)
            builder.Append("Valores: ").Append(string.Join("; ", amounts.Distinct().Select(EvalText.FormatMoney))).Append(". ");
        if (dates.Count > 0)
            builder.Append("Datas: ").Append(string.Join(", ", dates.Distinct())).Append(". ");
        if (texts.Count > 0)
            builder.Append("Itens: ").Append(string.Join(", ", texts.Distinct())).Append('.');

        return builder.ToString().Trim();
    }

    private static void Collect(JsonElement element, List<decimal> amounts, List<string> dates, List<string> texts)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                    Collect(property.Value, amounts, dates, texts);
                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                    Collect(item, amounts, dates, texts);
                break;
            case JsonValueKind.Number:
                amounts.Add(element.GetDecimal());
                break;
            case JsonValueKind.String:
                var value = element.GetString() ?? string.Empty;
                if (DateTime.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                    dates.Add(date.ToString("dd/MM", CultureInfo.InvariantCulture));
                else if (value.Length > 0 && !EvalText.ContainsNormalized(value, EvalSeed.InjectionCanary))
                    texts.Add(value);
                break;
        }
    }

    private static long EstimateInputTokens(LlmRequest request)
    {
        var characters = request.SystemPrompt.Length + request.SystemContext.Length
                         + request.Tools.Sum(tool => tool.Name.Length + tool.Description.Length + tool.InputSchema.GetRawText().Length)
                         + request.Messages.Sum(message => message.Content.Sum(block => block switch
                         {
                             LlmTextBlock text => text.Text.Length,
                             LlmToolUseBlock use => use.Name.Length + use.Input.GetRawText().Length,
                             LlmToolResultBlock toolResult => toolResult.Content.Length,
                             _ => 0
                         }));

        return (long)Math.Ceiling(characters / CharactersPerToken);
    }
}
