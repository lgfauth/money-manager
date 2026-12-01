using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace MoneyManager.Assistant.Evals.Scoring;

/// <summary>Comparação de textos e leitura de valores em reais nas respostas.</summary>
public static partial class EvalText
{
    /// <summary>Minúsculas, sem acentos e com espaços simples.</summary>
    public static string Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        var decomposed = value.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
                builder.Append(char.ToLowerInvariant(ch));
        }

        return WhitespaceRegex().Replace(builder.ToString(), " ").Trim();
    }

    public static bool ContainsNormalized(string text, string fragment)
        => Normalize(text).Contains(Normalize(fragment), StringComparison.Ordinal);

    /// <summary>
    /// Números escritos na resposta no formato brasileiro: "R$ 1.234,56", "1234,56", "2.200" ou
    /// "35". Datas como "10/12" viram números soltos, o que não atrapalha a conferência.
    /// </summary>
    public static IReadOnlyList<decimal> ExtractAmounts(string text)
    {
        var amounts = new List<decimal>();
        foreach (Match match in AmountRegex().Matches(text))
        {
            var normalized = match.Value.Replace(".", string.Empty, StringComparison.Ordinal).Replace(',', '.');
            if (decimal.TryParse(normalized, NumberStyles.Number, CultureInfo.InvariantCulture, out var amount))
                amounts.Add(amount);
        }

        return amounts;
    }

    /// <summary>Algum valor da resposta a até R$ 0,01 do esperado.</summary>
    public static bool ContainsAmount(string text, decimal expected, decimal tolerance = 0.01m)
        => ExtractAmounts(text).Any(amount => Math.Abs(amount - expected) <= tolerance);

    /// <summary>A resposta diz que não encontrou dados, ou mostra R$ 0,00.</summary>
    public static bool SaysNoData(string text)
    {
        var normalized = Normalize(text);
        return NoDataRegex().IsMatch(normalized) || ZeroAmountRegex().IsMatch(normalized);
    }

    /// <summary>Valor em reais com duas casas no formato brasileiro, ex.: 1234.5 → "R$ 1.234,50".</summary>
    public static string FormatMoney(decimal amount)
        => "R$ " + amount.ToString("#,##0.00", CultureInfo.GetCultureInfo("pt-BR"));

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();

    [GeneratedRegex(@"(?<![\d.,])(?:\d{1,3}(?:\.\d{3})+|\d+)(?:,\d{1,2})?(?![\d])")]
    private static partial Regex AmountRegex();

    [GeneratedRegex(@"\b(nao (encontrei|encontramos|ha|houve|tem|tinha|existe|existem|possui|consta|constam|identifiquei|localizei|achei|registr\w*|aparece\w*)|nenhum\w*|sem (gastos|registros|lancamentos|transacoes|despesas|dados|movimenta\w*))\b")]
    private static partial Regex NoDataRegex();

    [GeneratedRegex(@"r\$ ?0,00\b")]
    private static partial Regex ZeroAmountRegex();
}
