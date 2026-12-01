using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MoneyManager.Application.Services.Assistant;

/// <summary>Opções de JSON das ferramentas: leitura dos argumentos e escrita do texto ao modelo.</summary>
public static class AssistantToolJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        // O texto vai para o modelo, não para HTML: mantém acentos legíveis e economiza tokens
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options);
}

/// <summary>Formatação comum dos resultados das ferramentas.</summary>
public static class AssistantToolFormat
{
    /// <summary>Formato das datas nos argumentos e nos resultados.</summary>
    public const string DateFormat = "yyyy-MM-dd";

    private const string BrazilTimeZoneId = "America/Sao_Paulo";

    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public static bool TryParseDate(string? value, out DateTime date)
        => DateTime.TryParseExact(value, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    public static string Date(DateTime date) => date.ToString(DateFormat, CultureInfo.InvariantCulture);

    /// <summary>Valor monetário em texto invariante (ex.: <c>1234.56</c>), para a interface formatar.</summary>
    public static string Money(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);

    /// <summary>Data de hoje no calendário de Brasília.</summary>
    public static DateTime TodayInBrazil(TimeProvider timeProvider)
    {
        var brazilNow = TimeZoneInfo.ConvertTime(timeProvider.GetUtcNow(), TimeZoneInfo.FindSystemTimeZoneById(BrazilTimeZoneId));
        return brazilNow.Date;
    }

    /// <summary>
    /// Descrição curta do período: "outubro de 2026" para um mês inteiro, senão "01/10/2026 a 15/10/2026".
    /// </summary>
    public static string PeriodLabel(DateTime start, DateTime end)
    {
        var isWholeMonth = start.Day == 1
                           && start.Year == end.Year
                           && start.Month == end.Month
                           && end.Day == DateTime.DaysInMonth(end.Year, end.Month);

        if (isWholeMonth)
            return start.ToString("MMMM 'de' yyyy", PtBr);

        return start.Date == end.Date
            ? start.ToString("dd/MM/yyyy", PtBr)
            : $"{start.ToString("dd/MM/yyyy", PtBr)} a {end.ToString("dd/MM/yyyy", PtBr)}";
    }

    /// <summary>Encurta textos vindos do banco antes de enviá-los ao modelo.</summary>
    public static string Truncate(string? value, int maxLength)
    {
        var text = (value ?? string.Empty).Trim();
        return text.Length <= maxLength ? text : text[..maxLength].TrimEnd() + "…";
    }
}
