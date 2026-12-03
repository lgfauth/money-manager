using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using MoneyManager.Domain.Enums;

namespace MoneyManager.Domain.Entities;

/// <summary>
/// Job de importação de extrato de conta bancária (OFX, PDF, imagens ou planilha).
/// Os arquivos lidos pela IA ficam em <see cref="AccountStatementImportFile"/> só até o fim do processamento.
/// </summary>
[BsonIgnoreExtraElements]
public class AccountStatementImport
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string Id { get; set; } = ObjectId.GenerateNewId().ToString();

    [BsonElement("userId")]
    public string UserId { get; set; } = string.Empty;

    [BsonElement("accountId")]
    public string AccountId { get; set; } = string.Empty;

    [BsonElement("status")]
    [BsonRepresentation(BsonType.String)]
    public StatementImportStatus Status { get; set; } = StatementImportStatus.Queued;

    [BsonElement("sourceType")]
    [BsonRepresentation(BsonType.String)]
    public StatementImportSourceType SourceType { get; set; }

    [BsonElement("fileCount")]
    public int FileCount { get; set; }

    [BsonElement("attempts")]
    public int Attempts { get; set; }

    // Mensagem amigável (em português) exibida ao usuário quando o job falha.
    [BsonElement("errorMessage")]
    [BsonIgnoreIfNull]
    public string? ErrorMessage { get; set; }

    [BsonElement("statement")]
    [BsonIgnoreIfNull]
    public StatementImportDocumentInfo? Statement { get; set; }

    [BsonElement("warnings")]
    public List<StatementImportWarning> Warnings { get; set; } = [];

    [BsonElement("items")]
    public List<StatementImportItem> Items { get; set; } = [];

    [BsonElement("result")]
    [BsonIgnoreIfNull]
    public StatementImportConfirmationResult? Result { get; set; }

    [BsonElement("processingStartedAt")]
    [BsonIgnoreIfNull]
    public DateTime? ProcessingStartedAt { get; set; }

    [BsonElement("processedAt")]
    [BsonIgnoreIfNull]
    public DateTime? ProcessedAt { get; set; }

    [BsonElement("confirmedAt")]
    [BsonIgnoreIfNull]
    public DateTime? ConfirmedAt { get; set; }

    [BsonElement("createdAt")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [BsonElement("updatedAt")]
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    [BsonElement("version")]
    public int Version { get; set; } = 1;

    [BsonElement("isDeleted")]
    public bool IsDeleted { get; set; }
}

/// <summary>
/// Dados do extrato lidos do documento. Banco, agência e conta servem só para exibição:
/// a conta do sistema não tem número para comparar.
/// </summary>
[BsonIgnoreExtraElements]
public class StatementImportDocumentInfo
{
    [BsonElement("bankName")]
    [BsonIgnoreIfNull]
    public string? BankName { get; set; }

    [BsonElement("agency")]
    [BsonIgnoreIfNull]
    public string? Agency { get; set; }

    [BsonElement("accountNumber")]
    [BsonIgnoreIfNull]
    public string? AccountNumber { get; set; }

    [BsonElement("periodStart")]
    [BsonIgnoreIfNull]
    public DateTime? PeriodStart { get; set; }

    [BsonElement("periodEnd")]
    [BsonIgnoreIfNull]
    public DateTime? PeriodEnd { get; set; }

    [BsonElement("openingBalance")]
    [BsonIgnoreIfNull]
    public decimal? OpeningBalance { get; set; }

    [BsonElement("closingBalance")]
    [BsonIgnoreIfNull]
    public decimal? ClosingBalance { get; set; }

    // Data a que se refere o saldo final (LEDGERBAL/DTASOF no OFX).
    [BsonElement("closingBalanceDate")]
    [BsonIgnoreIfNull]
    public DateTime? ClosingBalanceDate { get; set; }
}

/// <summary>
/// Alerta geral da importação de extrato (não ligado a um item específico).
/// </summary>
[BsonIgnoreExtraElements]
public class StatementImportWarning
{
    [BsonElement("code")]
    [BsonRepresentation(BsonType.String)]
    public StatementImportWarningCode Code { get; set; }

    [BsonElement("message")]
    public string Message { get; set; } = string.Empty;

    [BsonElement("isBlocking")]
    public bool IsBlocking { get; set; }
}

/// <summary>
/// Lançamento lido do extrato, pendente de revisão do usuário.
/// </summary>
[BsonIgnoreExtraElements]
public class StatementImportItem
{
    [BsonElement("id")]
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    [BsonElement("date")]
    [BsonIgnoreIfNull]
    public DateTime? Date { get; set; }

    [BsonElement("description")]
    public string Description { get; set; } = string.Empty;

    // Sempre positivo; a direção fica em Type.
    [BsonElement("amount")]
    public decimal Amount { get; set; }

    // Income (crédito) ou Expense (débito).
    [BsonElement("type")]
    [BsonRepresentation(BsonType.String)]
    public TransactionType Type { get; set; } = TransactionType.Expense;

    // Identificador do lançamento no banco (FITID do OFX), quando houver.
    [BsonElement("bankTransactionId")]
    [BsonIgnoreIfNull]
    public string? BankTransactionId { get; set; }

    [BsonElement("source")]
    [BsonIgnoreIfNull]
    public StatementImportSourceReference? Source { get; set; }

    [BsonElement("categoryHint")]
    [BsonIgnoreIfNull]
    public string? CategoryHint { get; set; }

    // Categoria do usuário (do tipo do item) associada à dica, quando houver correspondência.
    [BsonElement("categoryId")]
    [BsonIgnoreIfNull]
    public string? CategoryId { get; set; }

    [BsonElement("confidence")]
    [BsonIgnoreIfNull]
    public decimal? Confidence { get; set; }

    [BsonElement("warnings")]
    [BsonRepresentation(BsonType.String)]
    public List<StatementImportWarningCode> Warnings { get; set; } = [];

    [BsonElement("matchStatus")]
    [BsonRepresentation(BsonType.String)]
    public StatementImportMatchStatus MatchStatus { get; set; } = StatementImportMatchStatus.New;

    // Transação existente correspondente (já cadastrada, já importada ou possível duplicada).
    [BsonElement("matchedTransaction")]
    [BsonIgnoreIfNull]
    public StatementImportMatchedTransaction? MatchedTransaction { get; set; }

    [BsonElement("isSelectedByDefault")]
    public bool IsSelectedByDefault { get; set; } = true;

    [BsonElement("fingerprint")]
    [BsonIgnoreIfNull]
    public string? Fingerprint { get; set; }
}

/// <summary>
/// Onde o item foi encontrado no documento: arquivo (imagem) e página, ou aba e linha da planilha.
/// </summary>
[BsonIgnoreExtraElements]
public class StatementImportSourceReference
{
    // Posição do arquivo no upload (0 = primeiro), relevante para imagens.
    [BsonElement("fileIndex")]
    [BsonIgnoreIfNull]
    public int? FileIndex { get; set; }

    [BsonElement("page")]
    [BsonIgnoreIfNull]
    public int? Page { get; set; }

    [BsonElement("sheet")]
    [BsonIgnoreIfNull]
    public string? Sheet { get; set; }

    [BsonElement("row")]
    [BsonIgnoreIfNull]
    public int? Row { get; set; }
}

/// <summary>
/// Resumo da transação já cadastrada que corresponde a um item, para o usuário conferir na revisão.
/// </summary>
[BsonIgnoreExtraElements]
public class StatementImportMatchedTransaction
{
    [BsonElement("transactionId")]
    public string TransactionId { get; set; } = string.Empty;

    [BsonElement("date")]
    public DateTime Date { get; set; }

    [BsonElement("description")]
    public string Description { get; set; } = string.Empty;

    [BsonElement("amount")]
    public decimal Amount { get; set; }

    [BsonElement("type")]
    [BsonRepresentation(BsonType.String)]
    public TransactionType Type { get; set; }
}

/// <summary>
/// Contadores do resultado da confirmação.
/// </summary>
[BsonIgnoreExtraElements]
public class StatementImportConfirmationResult
{
    [BsonElement("createdCount")]
    public int CreatedCount { get; set; }

    [BsonElement("skippedCount")]
    public int SkippedCount { get; set; }

    // Efeito líquido no saldo da conta: receitas criadas − despesas criadas.
    [BsonElement("netAmount")]
    public decimal NetAmount { get; set; }
}
