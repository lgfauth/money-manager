using System.Text.RegularExpressions;

namespace MoneyManager.Application.Services;

/// <summary>
/// Comparação de descrições da importação de extrato. Reusa a normalização da fatura
/// (<see cref="InvoiceImportText.NormalizeDescription"/>) e acrescenta regras próprias de extrato, sem mudar
/// as da fatura: remove o sufixo " (Recorrente)" das transações geradas por recorrência e ignora termos
/// genéricos de extrato (PIX, TED, ENVIADO...) na busca por palavra em comum.
/// </summary>
internal static partial class StatementImportText
{
    /// <summary>
    /// Termos que aparecem em lançamentos de pessoas e empresas diferentes. Sem esta lista, "PIX ENVIADO JOAO" e
    /// "PIX ENVIADO MARIA" de mesmo valor e data seriam tratados como a mesma transação. Inclui a lista da
    /// definição 011 e preposições/sufixos societários com 3 ou mais letras, que teriam o mesmo efeito.
    /// </summary>
    internal static readonly HashSet<string> GenericTerms = new(StringComparer.Ordinal)
    {
        // Definição 011
        "PIX", "TED", "DOC", "TRANSF", "TRANSFERENCIA", "ENVIADO", "ENVIADA", "RECEBIDO", "RECEBIDA",
        "PAGAMENTO", "PAGTO", "PGTO", "COMPRA", "DEBITO", "CREDITO", "CARTAO", "BOLETO", "SAQUE", "TARIFA",
        "CONTA", "ELO", "VISA", "MASTERCARD",
        // Preposições e sufixos societários
        "PARA", "DOS", "DAS", "COM", "POR", "NOS", "NAS", "LTDA", "EIRELI"
    };

    /// <summary>Descrição comparável: sufixo " (Recorrente)" removido e normalização da fatura.</summary>
    public static string NormalizeDescription(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        return InvoiceImportText.NormalizeDescription(RecurringSuffix().Replace(value, string.Empty));
    }

    /// <summary>
    /// Descrições semelhantes: iguais (normalizadas); ou, quando ao menos um lado tem palavra significativa
    /// (3+ letras, não numérica e fora de <see cref="GenericTerms"/>), uma contém a outra como palavras inteiras
    /// ou as duas compartilham uma palavra significativa. Sem palavra significativa dos dois lados, só a
    /// igualdade conta.
    /// </summary>
    public static bool LookAlike(string? a, string? b)
    {
        var na = NormalizeDescription(a);
        var nb = NormalizeDescription(b);
        if (na.Length == 0 || nb.Length == 0)
            return false;

        if (na == nb)
            return true;

        var significantA = SignificantWords(na);
        var significantB = SignificantWords(nb);
        if (significantA.Count == 0 && significantB.Count == 0)
            return false;

        if (ContainsWords(na, nb) || ContainsWords(nb, na))
            return true;

        return significantA.Overlaps(significantB);
    }

    private static HashSet<string> SignificantWords(string normalized) =>
        normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w.Length >= 3 && !w.All(char.IsDigit) && !GenericTerms.Contains(w))
            .ToHashSet(StringComparer.Ordinal);

    private static bool ContainsWords(string text, string part) =>
        $" {text} ".Contains($" {part} ", StringComparison.Ordinal);

    [GeneratedRegex(@"\(\s*recorrente\s*\)\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RecurringSuffix();
}
