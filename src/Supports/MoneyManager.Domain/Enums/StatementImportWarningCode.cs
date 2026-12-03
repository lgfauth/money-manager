using System.Text.Json.Serialization;

namespace MoneyManager.Domain.Enums;

/// <summary>
/// Códigos de alerta de uma importação de extrato — usados nos itens e nos alertas gerais.
/// O caráter bloqueante de cada alerta é definido pelas regras de revisão.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum StatementImportWarningCode
{
    // Alertas de item
    MissingDate,
    MissingDescription,
    InvalidAmount,
    FutureDate,
    OutOfAllowedPeriod,
    PossibleDuplicate,
    AlreadyRegistered,
    AlreadyImported,
    NotFoundInSpreadsheet,
    LowConfidence,

    // Alertas gerais da importação
    /// <summary>Saldo inicial + créditos − débitos lidos não fecha com o saldo final do extrato, após as releituras.</summary>
    BalanceMismatch,
    /// <summary>Já existe importação confirmada da mesma conta com período sobreposto.</summary>
    PeriodAlreadyImported,
    UnreadableContent,
    CellTruncated
}
