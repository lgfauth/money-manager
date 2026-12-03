namespace MoneyManager.Application.DTOs.Request;

/// <summary>
/// Confirmação da importação de extrato: os itens a cadastrar, já editados pelo usuário.
/// Itens fora da lista não são cadastrados.
/// </summary>
public class ConfirmStatementImportRequestDto
{
    public List<ConfirmStatementImportItemRequestDto> Items { get; set; } = [];
}

public class ConfirmStatementImportItemRequestDto
{
    /// <summary>Id do item lido do extrato (<c>StatementImportItem.Id</c>).</summary>
    public string Id { get; set; } = string.Empty;

    public DateTime? Date { get; set; }
    public string Description { get; set; } = string.Empty;

    /// <summary>Valor positivo; a direção vem de <see cref="Type"/>.</summary>
    public decimal Amount { get; set; }

    /// <summary><c>Income</c> (receita) ou <c>Expense</c> (despesa).</summary>
    public string Type { get; set; } = string.Empty;

    public string? CategoryId { get; set; }
}
