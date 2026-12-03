using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Interfaces;

namespace MoneyManager.Application.Services;

/// <summary>
/// Categoria sugerida para os lançamentos do extrato, usada no envio do OFX e no processamento pela IA. Vale,
/// nesta ordem: a categoria da transação mais recente do usuário (no último ano) com a mesma descrição normalizada
/// e o mesmo tipo do item; ou a categoria do usuário do tipo do item cujo nome é igual à dica da IA
/// (<see cref="StatementImportItem.CategoryHint"/>). A categoria precisa existir e ser do tipo do item.
/// </summary>
internal static class StatementImportCategorySuggestion
{
    /// <summary>Janela do histórico usado para sugerir a categoria de cada lançamento.</summary>
    public const int HistoryDays = 365;

    public static async Task ApplyAsync(IUnitOfWork unitOfWork, string userId, IReadOnlyList<StatementImportItem> items, DateTime nowUtc)
    {
        var categories = (await unitOfWork.Categories.GetByUserIdAsync(userId))
            .Where(c => c.UserId == userId && !c.IsDeleted)
            .ToList();
        if (categories.Count == 0)
            return;

        var typeById = categories.ToDictionary(c => c.Id, c => c.Type, StringComparer.Ordinal);

        // Nome normalizado + tipo → categoria (a primeira, se houver nomes repetidos)
        var byName = categories
            .Select(c => (Key: (InvoiceImportText.Normalize(c.Name), c.Type), c.Id))
            .Where(c => c.Key.Item1.Length > 0)
            .GroupBy(c => c.Key)
            .ToDictionary(g => g.Key, g => g.First().Id);

        var history = (await unitOfWork.Transactions.GetByUserFromDateAsync(userId, nowUtc.Date.AddDays(-HistoryDays)))
            .Where(t => t.UserId == userId && !t.IsDeleted
                        && t.Type is TransactionType.Income or TransactionType.Expense
                        && t.CategoryId is not null
                        && typeById.TryGetValue(t.CategoryId, out var type) && type == ToCategoryType(t.Type))
            .Select(t => (Key: StatementImportText.NormalizeDescription(t.Description), t.Type, t.CategoryId, t.Date, t.UpdatedAt))
            .Where(t => t.Key.Length > 0)
            .GroupBy(t => (t.Key, t.Type))
            .ToDictionary(
                g => g.Key,
                g => g.OrderByDescending(t => t.Date).ThenByDescending(t => t.UpdatedAt).First().CategoryId!);

        foreach (var item in items)
        {
            var key = StatementImportText.NormalizeDescription(item.Description);
            if (key.Length > 0 && history.TryGetValue((key, item.Type), out var categoryId))
            {
                item.CategoryId = categoryId;
                continue;
            }

            var hint = InvoiceImportText.Normalize(item.CategoryHint);
            if (hint.Length > 0 && byName.TryGetValue((hint, ToCategoryType(item.Type)), out var hinted))
                item.CategoryId = hinted;
        }
    }

    public static CategoryType ToCategoryType(TransactionType type) =>
        type == TransactionType.Income ? CategoryType.Income : CategoryType.Expense;
}
