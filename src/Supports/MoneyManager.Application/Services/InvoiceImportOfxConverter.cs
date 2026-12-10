using System.Text.RegularExpressions;
using MoneyManager.Domain.Enums;

namespace MoneyManager.Application.Services;

/// <summary>
/// Converte a fatura lida do OFX no mesmo modelo produzido pela IA, para que a montagem da revisão aplique as
/// regras existentes. Valor negativo é compra (valor absoluto); valor positivo é pagamento de fatura (ignorado)
/// quando a descrição começa por "Pagamento"/"Pagto"/"Pgto", senão estorno; valor zero vira item, bloqueado
/// depois pela regra de valor inválido. Parcela no fim da descrição ("Parcela 9/10", "Parcela 9 de 10", "9/10")
/// preenche parcela atual e total e sai da descrição. Sem titular, sem dígitos do cartão e sem dica de categoria.
/// </summary>
internal static partial class InvoiceImportOfxConverter
{
    public static InvoiceDocumentAnalysisResultDto Convert(OfxCreditCardStatement statement)
    {
        ArgumentNullException.ThrowIfNull(statement);

        var items = new List<InvoiceDocumentItemDto>();
        foreach (var transaction in statement.Transactions)
        {
            if (transaction.Amount > 0 && IsInvoicePayment(transaction.Description))
                continue;

            var (description, installment, total) = SplitInstallment(transaction.Description);

            items.Add(new InvoiceDocumentItemDto(
                Date: transaction.Date is { } d ? new InvoiceDocumentDateDto(d.Day, d.Month, d.Year) : null,
                Description: description,
                Amount: Math.Abs(transaction.Amount),
                Type: transaction.Amount > 0 ? CreditCardTransactionType.Refund : CreditCardTransactionType.Purchase,
                InstallmentNumber: installment,
                TotalInstallments: total,
                HolderName: null,
                HolderType: InvoiceImportHolderType.Unknown,
                CardLastDigits: null,
                CardType: InvoiceImportCardType.Unknown,
                Source: null,
                CategoryHint: null,
                Confidence: null,
                Notes: null));
        }

        var invoice = new InvoiceDocumentInfoDto(
            Issuer: statement.IssuerName,
            CardLastDigits: null,
            ClosingDate: null,
            DueDate: null,
            TotalAmount: null,
            IsOpenOrPartial: false);

        return new InvoiceDocumentAnalysisResultDto(invoice, items, Issues: [], Sections: null, IsOfx: true);
    }

    /// <summary>Pagamento da fatura: descrição normalizada começando por "PAGAMENTO", "PAGTO" ou "PGTO".</summary>
    internal static bool IsInvoicePayment(string? description) =>
        PaymentPattern().IsMatch(InvoiceImportText.Normalize(description));

    /// <summary>
    /// Separa a parcela do fim da descrição. Só vale com 1 ≤ atual ≤ total e total ≥ 2; se nada sobrar da
    /// descrição, ela é mantida inteira (a parcela é preenchida mesmo assim).
    /// </summary>
    internal static (string Description, int? InstallmentNumber, int? TotalInstallments) SplitInstallment(string? description)
    {
        var text = description?.Trim() ?? string.Empty;
        var match = InstallmentSuffixPattern().Match(text);
        if (!match.Success)
            return (text, null, null);

        var current = int.Parse(match.Groups["labeledCurrent"].Success ? match.Groups["labeledCurrent"].Value : match.Groups["current"].Value);
        var total = int.Parse(match.Groups["labeledTotal"].Success ? match.Groups["labeledTotal"].Value : match.Groups["total"].Value);
        if (total < 2 || current < 1 || current > total)
            return (text, null, null);

        var remaining = text[..match.Index].TrimEnd(' ', '-', '–', '—').Trim();
        return (remaining.Length > 0 ? remaining : text, current, total);
    }

    [GeneratedRegex(@"^(PAGAMENTO|PAGTO|PGTO)\b", RegexOptions.CultureInvariant)]
    private static partial Regex PaymentPattern();

    [GeneratedRegex(
        @"(?:^|[\s\-–—]+)(?:(?:PARCELA|PARC\.?)\s*(?<labeledCurrent>\d{1,3})\s*(?:/|DE)\s*(?<labeledTotal>\d{1,3})|(?<current>\d{1,3})\s*/\s*(?<total>\d{1,3}))\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex InstallmentSuffixPattern();
}
