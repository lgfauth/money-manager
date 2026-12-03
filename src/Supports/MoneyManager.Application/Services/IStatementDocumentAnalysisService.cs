using MoneyManager.Domain.Enums;

namespace MoneyManager.Application.Services;

/// <summary>
/// Extrai dados e lançamentos de um extrato de conta bancária (PDF, imagens ou texto de planilha) usando IA.
/// Lança <see cref="MoneyManager.Domain.Exceptions.StatementDocumentAnalysisException"/> em caso de falha,
/// indicando se ela é temporária ou definitiva.
/// </summary>
public interface IStatementDocumentAnalysisService
{
    Task<StatementDocumentAnalysisResultDto> AnalyzeAsync(
        StatementDocumentAnalysisRequestDto request,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Arquivo já normalizado: <c>application/pdf</c>, <c>image/*</c> ou <c>text/plain</c> (tabela da planilha, UTF-8).
/// </summary>
public sealed record StatementDocumentFileDto(string ContentType, byte[] Content);

/// <summary>
/// Entrada da análise. <paramref name="Today"/> é a data de hoje informada à IA (sem ela o modelo não sabe a data atual).
/// <paramref name="IncomeCategoryNames"/> e <paramref name="ExpenseCategoryNames"/> são as categorias de receita e de
/// despesa do usuário; a IA sugere a de cada item pela direção (vazio ou null: sem sugestão daquele tipo).
/// <paramref name="Model"/> substitui o modelo configurado só nesta chamada (null: modelo padrão do serviço).
/// </summary>
public sealed record StatementDocumentAnalysisRequestDto(
    StatementImportSourceType SourceType,
    IReadOnlyList<StatementDocumentFileDto> Files,
    DateOnly Today,
    IReadOnlyList<string>? IncomeCategoryNames = null,
    IReadOnlyList<string>? ExpenseCategoryNames = null,
    string? Model = null);

/// <summary>
/// Data lida do documento. <paramref name="Year"/> é null quando o documento não mostra o ano
/// (ex.: "12/10"); a regra de ano é aplicada depois, no processamento.
/// </summary>
public sealed record StatementDocumentDateDto(int Day, int Month, int? Year);

/// <summary>
/// Dados do extrato. Banco, agência e conta servem só para exibição. Os saldos mantêm o sinal impresso
/// (negativo quando a conta está no cheque especial); <paramref name="ClosingBalanceDate"/> é a data a que
/// o saldo final se refere.
/// </summary>
public sealed record StatementDocumentInfoDto(
    string? BankName,
    string? Agency,
    string? AccountNumber,
    StatementDocumentDateDto? PeriodStart,
    StatementDocumentDateDto? PeriodEnd,
    decimal? OpeningBalance,
    decimal? ClosingBalance,
    StatementDocumentDateDto? ClosingBalanceDate);

/// <summary>
/// Onde o item aparece: <paramref name="FileIndex"/> (0 = primeiro arquivo) e página, ou aba e linha da planilha.
/// </summary>
public sealed record StatementDocumentSourceDto(int? FileIndex, int? Page, string? Sheet, int? Row);

/// <summary>
/// Lançamento extraído. <paramref name="Amount"/> é sempre positivo (null quando ilegível); a direção fica em
/// <paramref name="Type"/>: <see cref="TransactionType.Income"/> (crédito) ou <see cref="TransactionType.Expense"/> (débito).
/// <paramref name="CategoryHint"/> é o nome de uma categoria do usuário do tipo do item, como devolvido pela IA.
/// </summary>
public sealed record StatementDocumentItemDto(
    StatementDocumentDateDto? Date,
    string Description,
    decimal? Amount,
    TransactionType Type,
    StatementDocumentSourceDto? Source,
    string? CategoryHint,
    decimal? Confidence);

/// <summary>
/// Resultado da análise: dados do extrato, lançamentos e pendências (problemas reais de leitura, em português).
/// </summary>
public sealed record StatementDocumentAnalysisResultDto(
    StatementDocumentInfoDto Statement,
    IReadOnlyList<StatementDocumentItemDto> Items,
    IReadOnlyList<string> Issues);
