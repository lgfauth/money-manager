using System.Text.Json.Serialization;

namespace MoneyManager.Domain.Enums;

/// <summary>
/// Situação de um lançamento do extrato na comparação com as transações já cadastradas na conta.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum StatementImportMatchStatus
{
    /// <summary>Sem correspondência: vem marcado (salvo alerta bloqueante).</summary>
    New,
    /// <summary>Mesmo valor e direção, com data a até 1 dia ou descrição diferente: vem desmarcado, mas pode ser marcado.</summary>
    PossibleDuplicate,
    /// <summary>Mesmo valor, direção, data e descrição semelhante: somente leitura, nunca é cadastrado.</summary>
    AlreadyRegistered,
    /// <summary>Fingerprint já gravado numa transação da conta (importação anterior): somente leitura.</summary>
    AlreadyImported
}
