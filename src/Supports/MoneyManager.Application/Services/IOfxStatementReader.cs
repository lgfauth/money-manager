namespace MoneyManager.Application.Services;

/// <summary>
/// Lê um arquivo OFX de conta corrente, poupança ou investimento (OFX 1.x em SGML ou 2.x em XML) sem IA.
/// Lança <see cref="MoneyManager.Domain.Exceptions.InvalidStatementFileException"/>, com mensagem em português,
/// quando o arquivo não pode ser usado.
/// </summary>
public interface IOfxStatementReader
{
    OfxStatement Read(byte[] content);
}

/// <summary>
/// Extrato lido do OFX. Banco, agência e conta servem só para exibição. As datas são o dia do calendário
/// informado no arquivo, à meia-noite UTC (sem conversão de fuso), como as demais datas sem horário.
/// <paramref name="LedgerBalance"/> e <paramref name="LedgerBalanceDate"/> vêm de <c>LEDGERBAL</c>.
/// </summary>
public sealed record OfxStatement(
    string? BankName,
    string? BankId,
    string? BranchId,
    string? AccountId,
    string? AccountType,
    DateTime? PeriodStart,
    DateTime? PeriodEnd,
    decimal? LedgerBalance,
    DateTime? LedgerBalanceDate,
    IReadOnlyList<OfxStatementTransaction> Transactions);

/// <summary>
/// Lançamento do OFX. <paramref name="Amount"/> mantém o sinal do arquivo (negativo = débito, positivo = crédito,
/// zero quando ausente ou ilegível). <paramref name="Date"/> é null quando o arquivo não traz data válida.
/// <paramref name="FitId"/> é o identificador do lançamento no banco; <paramref name="BankType"/> é o <c>TRNTYPE</c>.
/// </summary>
public sealed record OfxStatementTransaction(
    DateTime? Date,
    decimal Amount,
    string Description,
    string? FitId,
    string? BankType);
