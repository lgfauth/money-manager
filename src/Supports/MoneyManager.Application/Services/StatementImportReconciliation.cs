using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Interfaces;

namespace MoneyManager.Application.Services;

/// <summary>
/// Conciliação do sync do Open Finance com transações da importação de extrato: quando a conta é vinculada ao
/// banco depois da importação, o sync adota a transação importada correspondente em vez de criar outra. Mesmo
/// padrão da conciliação da importação de fatura no <c>BankConnectionService</c>: só transações de origem
/// <c>statement_import</c> ainda sem <c>ExternalId</c> são candidatas, e cada uma é adotada no máximo uma vez.
/// </summary>
internal static class StatementImportReconciliation
{
    /// <summary>Distância máxima, em dias, entre a data do banco e a da transação importada.</summary>
    public const int DateToleranceDays = 1;

    /// <summary>
    /// Transação que o sync da conta pode adotar: importada por extrato nesta conta (não uma transferência que
    /// apenas entra nela), receita ou despesa, não excluída e ainda não conciliada.
    /// </summary>
    public static bool IsCandidate(Transaction transaction, string accountId) =>
        transaction.Source == AccountStatementImportService.StatementImportSource
        && transaction.AccountId == accountId
        && string.IsNullOrEmpty(transaction.ExternalId)
        && !transaction.IsDeleted
        && transaction.Type is TransactionType.Income or TransactionType.Expense;

    /// <summary>
    /// Candidata correspondente à transação do banco: mesmo valor, mesma direção (valor negativo do banco é
    /// despesa) e data com até 1 dia de diferença. Entre várias, prefere a data mais próxima, depois a descrição
    /// semelhante e, por fim, a mais antiga — o desempate só troca qual transação recebe o <c>ExternalId</c>,
    /// sem perder lançamento. Null quando nenhuma corresponde.
    /// </summary>
    public static Transaction? FindMatch(
        IReadOnlyCollection<Transaction> candidates, BankMcpTransaction bankTransaction)
    {
        if (candidates.Count == 0)
            return null;

        var amount = Math.Abs(bankTransaction.Amount);
        var direction = bankTransaction.Amount < 0 ? TransactionType.Expense : TransactionType.Income;
        var date = bankTransaction.Date.Date;

        return candidates
            .Where(t => string.IsNullOrEmpty(t.ExternalId)
                && t.Type == direction
                && t.Amount == amount
                && Math.Abs((t.Date.Date - date).TotalDays) <= DateToleranceDays)
            .OrderBy(t => Math.Abs((t.Date.Date - date).TotalDays))
            .ThenBy(t => StatementImportText.LookAlike(t.Description, bankTransaction.Description) ? 0 : 1)
            .ThenBy(t => t.CreatedAt)
            .ThenBy(t => t.Id, StringComparer.Ordinal)
            .FirstOrDefault();
    }
}
