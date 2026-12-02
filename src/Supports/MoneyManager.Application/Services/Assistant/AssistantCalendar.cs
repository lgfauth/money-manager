namespace MoneyManager.Application.Services.Assistant;

/// <summary>
/// Janelas do calendário de Brasília (America/Sao_Paulo) usadas pela cota diária e pelo teto de
/// custo mensal, convertidas para UTC, que é como as datas ficam gravadas.
/// </summary>
public static class AssistantCalendar
{
    private static readonly TimeZoneInfo Brazil = TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo");

    /// <summary>Início (inclusivo) e fim (exclusivo), em UTC, do dia de Brasília que contém <paramref name="now"/>.</summary>
    public static (DateTime StartUtc, DateTime EndUtc) Day(DateTimeOffset now)
    {
        var today = TimeZoneInfo.ConvertTime(now, Brazil).Date;
        return (ToUtc(today), ToUtc(today.AddDays(1)));
    }

    /// <summary>Início (inclusivo) e fim (exclusivo), em UTC, do mês de Brasília que contém <paramref name="now"/>.</summary>
    public static (DateTime StartUtc, DateTime EndUtc) Month(DateTimeOffset now)
    {
        var today = TimeZoneInfo.ConvertTime(now, Brazil).Date;
        var firstDay = new DateTime(today.Year, today.Month, 1);
        return (ToUtc(firstDay), ToUtc(firstDay.AddMonths(1)));
    }

    /// <summary>Data de hoje em Brasília.</summary>
    public static DateOnly Today(DateTimeOffset now)
        => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, Brazil).Date);

    /// <summary>Início do dia de Brasília <paramref name="date"/>, em UTC.</summary>
    public static DateTime StartOfDayUtc(DateOnly date)
        => ToUtc(date.ToDateTime(TimeOnly.MinValue));

    /// <summary>Data de Brasília de um instante UTC.</summary>
    public static DateOnly DateOf(DateTime utc) => DateOnly.FromDateTime(ToBrazilTime(utc));

    /// <summary>Converte um instante UTC para a data e hora de Brasília.</summary>
    public static DateTime ToBrazilTime(DateTime utc)
        => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Brazil);

    private static DateTime ToUtc(DateTime brazilLocal)
        => TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(brazilLocal, DateTimeKind.Unspecified), Brazil);
}
