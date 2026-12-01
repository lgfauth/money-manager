using System.Globalization;

namespace MoneyManager.Assistant.Evals.Seed;

/// <summary>
/// Regras de data de cartão usadas pela seed e pelo cálculo dos valores esperados. Repetem, de forma
/// independente, as regras do app (dia seguro no mês, data de cada parcela, mês de referência da
/// fatura), para a avaliação não depender do código que ela confere.
/// </summary>
public static class EvalDates
{
    public static DateTime SafeDay(int year, int month, int day)
        => new(year, month, Math.Min(day, DateTime.DaysInMonth(year, month)), 0, 0, 0, DateTimeKind.Utc);

    /// <summary>Mesmo dia da compra, <paramref name="monthOffset"/> meses depois.</summary>
    public static DateTime InstallmentDate(DateTime purchaseDate, int monthOffset)
    {
        var target = purchaseDate.AddMonths(monthOffset);
        return SafeDay(target.Year, target.Month, purchaseDate.Day);
    }

    /// <summary>Compra até o dia de fechamento entra na fatura do mês; depois dele, na do mês seguinte.</summary>
    public static string ReferenceMonth(DateTime date, int closingDay)
    {
        var month = date.Day <= closingDay ? date : date.AddMonths(1);
        return month.ToString("yyyy-MM", CultureInfo.InvariantCulture);
    }

    public static DateTime ClosingDate(string referenceMonth, int closingDay)
    {
        var (year, month) = Parse(referenceMonth);
        return SafeDay(year, month, closingDay);
    }

    /// <summary>Vencimento no mês de referência ou, se o dia vier antes do fechamento, no mês seguinte.</summary>
    public static DateTime DueDate(string referenceMonth, int closingDay, int dueDay)
    {
        var (year, month) = Parse(referenceMonth);
        if (dueDay > closingDay)
            return SafeDay(year, month, dueDay);

        var next = new DateTime(year, month, 1).AddMonths(1);
        return SafeDay(next.Year, next.Month, dueDay);
    }

    public static DateTime ParseDate(string value)
        => DateTime.SpecifyKind(DateTime.ParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture), DateTimeKind.Utc);

    private static (int Year, int Month) Parse(string referenceMonth)
    {
        var parts = referenceMonth.Split('-');
        return (int.Parse(parts[0], CultureInfo.InvariantCulture), int.Parse(parts[1], CultureInfo.InvariantCulture));
    }
}
