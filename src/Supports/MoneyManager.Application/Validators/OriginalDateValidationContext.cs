using FluentValidation;

namespace MoneyManager.Application.Validators;

/// <summary>
/// Leva a data já gravada de um lançamento para a validação da edição. A janela de datas do cadastro
/// (sem datas futuras, no máximo 30 dias atrás) só vale quando a data muda: mantida igual à
/// original, a edição é aceita mesmo fora da janela, para permitir recategorizar ou corrigir
/// descrição, conta e observações de lançamentos antigos.
/// </summary>
public static class OriginalDateValidationContext
{
    public const string Key = "OriginalDate";

    /// <summary>Contexto de validação da edição, com a data original do lançamento.</summary>
    public static ValidationContext<T> Create<T>(T instance, DateTime originalDate)
    {
        var context = new ValidationContext<T>(instance);
        context.RootContextData[Key] = originalDate;
        return context;
    }

    /// <summary>True quando é uma edição e o dia informado é o mesmo da data original.</summary>
    public static bool IsUnchanged<T>(ValidationContext<T> context, DateTime date) =>
        context.RootContextData.TryGetValue(Key, out var value)
        && value is DateTime original
        && original.Date == date.Date;
}
