namespace MoneyManager.Application.DTOs.Response;

/// <summary>
/// Conta que pode receber importação de extrato (corrente, poupança ou investimento, não excluída).
/// Conta sincronizada pelo Open Finance aparece com <see cref="IsSyncedByOpenFinance"/> e o motivo em
/// <see cref="BlockedReason"/>, para a tela mostrá-la desabilitada.
/// </summary>
public class StatementImportAccountResponseDto
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public string Color { get; set; } = string.Empty;
    public decimal Balance { get; set; }
    public bool IsSyncedByOpenFinance { get; set; }
    public string? BlockedReason { get; set; }
}

/// <summary>Importação de extrato com os dados lidos e os itens classificados, para acompanhamento e revisão.</summary>
public class AccountStatementImportResponseDto
{
    public string Id { get; set; } = string.Empty;
    public string AccountId { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string SourceType { get; set; } = string.Empty;
    public int FileCount { get; set; }
    public string? ErrorMessage { get; set; }
    public StatementImportDocumentInfoResponseDto? Statement { get; set; }

    /// <summary>
    /// Saldo da conta na data do saldo final do extrato (saldo atual − efeito das transações posteriores).
    /// Só na consulta individual de uma importação em revisão com saldo final lido; senão null.
    /// </summary>
    public decimal? AccountBalanceAtStatementDate { get; set; }

    public List<StatementImportWarningResponseDto> Warnings { get; set; } = [];
    public List<StatementImportItemResponseDto> Items { get; set; } = [];
    public StatementImportConfirmationResultResponseDto? Result { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public DateTime? ProcessedAt { get; set; }
    public DateTime? ConfirmedAt { get; set; }
    public int Version { get; set; }
}

public class StatementImportDocumentInfoResponseDto
{
    public string? BankName { get; set; }
    public string? Agency { get; set; }
    public string? AccountNumber { get; set; }
    public DateTime? PeriodStart { get; set; }
    public DateTime? PeriodEnd { get; set; }
    public decimal? OpeningBalance { get; set; }
    public decimal? ClosingBalance { get; set; }
    public DateTime? ClosingBalanceDate { get; set; }
}

public class StatementImportWarningResponseDto
{
    public string Code { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public bool IsBlocking { get; set; }
}

public class StatementImportItemWarningResponseDto
{
    public string Code { get; set; } = string.Empty;
    public bool IsBlocking { get; set; }
}

public class StatementImportItemResponseDto
{
    public string Id { get; set; } = string.Empty;
    public DateTime? Date { get; set; }
    public string Description { get; set; } = string.Empty;

    /// <summary>Sempre positivo; a direção fica em <see cref="Type"/> (Income = crédito, Expense = débito).</summary>
    public decimal Amount { get; set; }

    public string Type { get; set; } = string.Empty;
    public StatementImportSourceResponseDto? Source { get; set; }
    public string? CategoryHint { get; set; }
    public string? CategoryId { get; set; }
    public decimal? Confidence { get; set; }
    public List<StatementImportItemWarningResponseDto> Warnings { get; set; } = [];

    /// <summary>New, PossibleDuplicate, AlreadyRegistered ou AlreadyImported.</summary>
    public string MatchStatus { get; set; } = string.Empty;

    public StatementImportMatchedTransactionResponseDto? MatchedTransaction { get; set; }
    public bool IsSelectedByDefault { get; set; }

    /// <summary>Já está na conta (já cadastrado ou já importado): somente leitura, nunca é cadastrado.</summary>
    public bool IsReadOnly { get; set; }
}

public class StatementImportSourceResponseDto
{
    public int? FileIndex { get; set; }
    public int? Page { get; set; }
    public string? Sheet { get; set; }
    public int? Row { get; set; }
}

public class StatementImportMatchedTransactionResponseDto
{
    public string TransactionId { get; set; } = string.Empty;
    public DateTime Date { get; set; }
    public string Description { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string Type { get; set; } = string.Empty;
}

public class StatementImportConfirmationResultResponseDto
{
    public int CreatedCount { get; set; }
    public int SkippedCount { get; set; }
    public decimal NetAmount { get; set; }
}
