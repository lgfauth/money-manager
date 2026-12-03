using System.Globalization;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Interfaces;

namespace MoneyManager.Application.Services;

/// <summary>
/// Regras de revisão da importação de extrato: validação de cada item (data, período de 93 dias, valor,
/// descrição), comparação com as transações da conta, seleção padrão, alerta de período já importado e saldo
/// da conta na data do saldo do extrato. Pode ser reaplicado sobre o mesmo job (confirmação) sem acumular alertas.
/// </summary>
public interface IStatementImportReviewService
{
    /// <summary>
    /// Aplica regras, fingerprint, comparação com a conta e o alerta de período já importado aos itens do job.
    /// <paramref name="today"/> é a data de hoje no Brasil.
    /// </summary>
    Task ApplyAsync(AccountStatementImport job, DateOnly today);

    /// <summary>Alertas de regra do item (sem os de comparação e os de leitura).</summary>
    IReadOnlyList<StatementImportWarningCode> ValidateItem(StatementImportItem item, DateOnly today);

    /// <summary>
    /// Saldo da conta na data do saldo final do extrato (<c>ClosingBalanceDate</c>, ou o fim do período quando
    /// faltar): saldo atual menos o efeito das transações da conta com data posterior. Null quando o extrato não
    /// traz saldo final ou não há data de referência.
    /// </summary>
    Task<decimal?> GetAccountBalanceAtStatementDateAsync(AccountStatementImport job, Account account);
}

public class StatementImportReviewService : IStatementImportReviewService
{
    /// <summary>Quantos dias para trás um lançamento pode ter (cobre um extrato de 3 meses de 31 dias).</summary>
    public const int MaxDaysInPast = 93;

    private static readonly HashSet<StatementImportWarningCode> BlockingItemCodes =
    [
        StatementImportWarningCode.MissingDate,
        StatementImportWarningCode.MissingDescription,
        StatementImportWarningCode.InvalidAmount,
        StatementImportWarningCode.FutureDate,
        StatementImportWarningCode.OutOfAllowedPeriod,
        StatementImportWarningCode.NotFoundInSpreadsheet
    ];

    // Códigos recalculados pelas regras de item (os de leitura, como NotFoundInSpreadsheet e LowConfidence, ficam)
    private static readonly HashSet<StatementImportWarningCode> RuleCodes =
    [
        StatementImportWarningCode.MissingDate,
        StatementImportWarningCode.MissingDescription,
        StatementImportWarningCode.InvalidAmount,
        StatementImportWarningCode.FutureDate,
        StatementImportWarningCode.OutOfAllowedPeriod
    ];

    private readonly IUnitOfWork _unitOfWork;

    public StatementImportReviewService(IUnitOfWork unitOfWork)
    {
        _unitOfWork = unitOfWork;
    }

    /// <summary>Alertas de item que impedem a confirmação sem correção.</summary>
    public static bool IsBlocking(StatementImportWarningCode code) => BlockingItemCodes.Contains(code);

    /// <summary>Item que nunca pode ser cadastrado: já está na conta (somente leitura na revisão).</summary>
    public static bool IsReadOnly(StatementImportItem item) =>
        item.MatchStatus is StatementImportMatchStatus.AlreadyRegistered or StatementImportMatchStatus.AlreadyImported;

    public IReadOnlyList<StatementImportWarningCode> ValidateItem(StatementImportItem item, DateOnly today)
    {
        var codes = new List<StatementImportWarningCode>();
        var todayDate = today.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);

        if (item.Date is null)
        {
            codes.Add(StatementImportWarningCode.MissingDate);
        }
        else
        {
            var date = item.Date.Value.Date;
            if (date > todayDate)
                codes.Add(StatementImportWarningCode.FutureDate);
            else if (date < todayDate.AddDays(-MaxDaysInPast))
                codes.Add(StatementImportWarningCode.OutOfAllowedPeriod);
        }

        if (string.IsNullOrWhiteSpace(item.Description))
            codes.Add(StatementImportWarningCode.MissingDescription);

        if (item.Amount <= 0)
            codes.Add(StatementImportWarningCode.InvalidAmount);

        return codes;
    }

    public async Task ApplyAsync(AccountStatementImport job, DateOnly today)
    {
        foreach (var item in job.Items)
        {
            item.Warnings.RemoveAll(RuleCodes.Contains);
            item.Warnings.InsertRange(0, ValidateItem(item, today));
        }

        StatementImportMatcher.AssignFingerprints(job.AccountId, job.Items);

        var existing = await LoadExistingTransactionsAsync(job);
        StatementImportMatcher.Apply(job.AccountId, job.Items, existing);

        foreach (var item in job.Items)
        {
            item.IsSelectedByDefault = !item.Warnings.Any(IsBlocking)
                                       && item.MatchStatus == StatementImportMatchStatus.New;
        }

        await ApplyPeriodAlreadyImportedWarningAsync(job);
    }

    public async Task<decimal?> GetAccountBalanceAtStatementDateAsync(AccountStatementImport job, Account account)
    {
        var statement = job.Statement;
        var balanceDate = statement?.ClosingBalanceDate ?? statement?.PeriodEnd;
        if (statement?.ClosingBalance is null || balanceDate is null)
            return null;

        var later = await _unitOfWork.Transactions.GetByAccountInPeriodAsync(
            job.UserId, account.Id, balanceDate.Value.Date.AddDays(1), null);

        var laterEffect = later
            .Where(t => t.UserId == job.UserId && !t.IsDeleted)
            .Sum(t => StatementImportMatcher.BalanceEffect(t, account.Id));

        return account.Balance - laterEffect;
    }

    /// <summary>
    /// Transações candidatas: as que movimentam a conta entre a menor e a maior data dos itens (±1 dia) e as que
    /// já têm o fingerprint de algum item (reimportação, mesmo com data editada).
    /// </summary>
    private async Task<IReadOnlyList<Transaction>> LoadExistingTransactionsAsync(AccountStatementImport job)
    {
        var result = new List<Transaction>();

        var dates = job.Items.Where(i => i.Date is not null).Select(i => i.Date!.Value.Date).ToList();
        if (dates.Count > 0)
        {
            var inPeriod = await _unitOfWork.Transactions.GetByAccountInPeriodAsync(
                job.UserId,
                job.AccountId,
                dates.Min().AddDays(-StatementImportMatcher.DateToleranceDays),
                dates.Max().AddDays(StatementImportMatcher.DateToleranceDays));
            result.AddRange(inPeriod);
        }

        var fingerprints = job.Items.Select(i => i.Fingerprint).OfType<string>().ToList();
        if (fingerprints.Count > 0)
        {
            var byFingerprint = await _unitOfWork.Transactions.GetByImportFingerprintsAsync(job.UserId, job.AccountId, fingerprints);
            result.AddRange(byFingerprint);
        }

        return result.Where(t => t.UserId == job.UserId).ToList();
    }

    /// <summary>
    /// Alerta geral informativo quando há importação confirmada da mesma conta com período sobreposto ao do
    /// extrato (período lido ou, sem ele, a menor e a maior data dos itens).
    /// </summary>
    private async Task ApplyPeriodAlreadyImportedWarningAsync(AccountStatementImport job)
    {
        job.Warnings.RemoveAll(w => w.Code == StatementImportWarningCode.PeriodAlreadyImported);

        var dates = job.Items.Where(i => i.Date is not null).Select(i => i.Date!.Value.Date).ToList();
        var start = job.Statement?.PeriodStart ?? (dates.Count > 0 ? dates.Min() : (DateTime?)null);
        var end = job.Statement?.PeriodEnd ?? (dates.Count > 0 ? dates.Max() : (DateTime?)null);
        if (start is null || end is null)
            return;

        var previous = (await _unitOfWork.AccountStatementImports.GetConfirmedOverlappingAsync(
                job.UserId, job.AccountId, start.Value, end.Value))
            .Where(i => i.Id != job.Id && i.UserId == job.UserId)
            .OrderByDescending(i => i.ConfirmedAt)
            .FirstOrDefault();
        if (previous is null)
            return;

        var when = previous.ConfirmedAt ?? previous.UpdatedAt;
        job.Warnings.Add(new StatementImportWarning
        {
            Code = StatementImportWarningCode.PeriodAlreadyImported,
            Message = $"Parte deste período já foi importada em {when.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)}. " +
                      "Os lançamentos já cadastrados aparecem só para conferência.",
            IsBlocking = false
        });
    }
}
