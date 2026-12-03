using System.Globalization;
using System.Text;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Exceptions;
using MoneyManager.Domain.Interfaces;
using MoneyManager.Domain.Seeds;
using MoneyManager.Observability;

namespace MoneyManager.Application.Services;

/// <summary>
/// Processamento das importações de extrato (PDF, imagens e planilha) pelo Worker: recupera jobs presos, expira
/// jobs antigos, reserva e processa os jobs da fila (IA → conferência de saldos com releitura → regras e
/// comparação com a conta), grava o resultado e apaga os arquivos. O usuário é avisado pelo frontend, que
/// acompanha o status do job. Nunca registra em log conteúdo do documento, descrições, valores ou dados bancários.
/// </summary>
public interface IStatementImportProcessingService
{
    /// <summary>Indica se há trabalho para o Worker (job na fila ou preso em processamento).</summary>
    Task<bool> HasPendingWorkAsync(DateTime nowUtc, StatementImportProcessingSettings settings);

    /// <summary><paramref name="today"/> é a data de hoje no Brasil.</summary>
    Task<StatementImportProcessingSummary> ProcessPendingAsync(
        DateTime nowUtc,
        DateOnly today,
        StatementImportProcessingSettings settings,
        CancellationToken cancellationToken);
}

/// <summary>Parâmetros do processamento (vindos das opções do Worker).</summary>
public sealed record StatementImportProcessingSettings
{
    /// <summary>Tentativas antes de o job ir para Failed em falhas temporárias.</summary>
    public int MaxAttempts { get; init; } = 3;

    /// <summary>Job em Processing há mais tempo que isto é considerado preso e volta para a fila.</summary>
    public TimeSpan StuckAfter { get; init; } = TimeSpan.FromMinutes(25);

    /// <summary>Job Queued há mais tempo que isto expira (os arquivos já foram removidos pelo TTL).</summary>
    public TimeSpan QueuedExpiration { get; init; } = TimeSpan.FromHours(24);

    /// <summary>Limite de tempo do processamento de um job; deve ser menor que <see cref="StuckAfter"/>.</summary>
    public TimeSpan JobTimeout { get; init; } = TimeSpan.FromMinutes(20);

    /// <summary>Máximo de jobs processados por ciclo do Worker.</summary>
    public int MaxJobsPerCycle { get; init; } = 5;

    /// <summary>
    /// Leituras com o modelo padrão enquanto os saldos não conferem, antes da leitura de contingência.
    /// </summary>
    public int DefaultModelReads { get; init; } = 3;

    /// <summary>Modelo da última leitura, quando as leituras com o modelo padrão não conferem com os saldos.</summary>
    public string FallbackModel { get; init; } = InvoiceImportProcessingSettings.DefaultFallbackModel;
}

public sealed record StatementImportProcessingSummary(int Recovered, int Expired, int Succeeded, int Failed, int Retried);

public class StatementImportProcessingService : IStatementImportProcessingService
{
    public const string ExpiredFilesMessage = "Os arquivos do extrato expiraram. Envie o extrato novamente.";
    public const string AccountNotFoundMessage =
        "A conta escolhida para a importação não foi encontrada ou não aceita extrato. Envie o extrato novamente.";
    public const string TooManyAttemptsMessage =
        "Não foi possível ler o extrato depois de várias tentativas. Envie o extrato novamente mais tarde.";
    public const string NoItemsMessage =
        "Nenhum lançamento foi encontrado no extrato. Confira se o arquivo é o extrato da conta e se o período tem movimentações.";

    /// <summary>Tolerância da conferência de saldos (arredondamento).</summary>
    public const decimal BalanceTolerance = 0.01m;

    /// <summary>Confiança abaixo da qual o item recebe o alerta informativo de leitura incerta.</summary>
    public const decimal LowConfidenceThreshold = 0.5m;

    /// <summary>Tamanho máximo da descrição de um item, como no OFX.</summary>
    public const int MaxDescriptionLength = 500;

    private readonly IUnitOfWork _unitOfWork;
    private readonly IStatementDocumentAnalysisService _analysisService;
    private readonly IStatementImportReviewService _reviewService;
    private readonly IAccountStatementImportEligibilityService _eligibilityService;
    private readonly IProcessLogger _processLogger;

    public StatementImportProcessingService(
        IUnitOfWork unitOfWork,
        IStatementDocumentAnalysisService analysisService,
        IStatementImportReviewService reviewService,
        IAccountStatementImportEligibilityService eligibilityService,
        IProcessLogger processLogger)
    {
        _unitOfWork = unitOfWork;
        _analysisService = analysisService;
        _reviewService = reviewService;
        _eligibilityService = eligibilityService;
        _processLogger = processLogger;
    }

    public async Task<bool> HasPendingWorkAsync(DateTime nowUtc, StatementImportProcessingSettings settings)
    {
        if (await _unitOfWork.AccountStatementImports.AnyQueuedAsync())
            return true;

        var stuck = await _unitOfWork.AccountStatementImports.GetStuckProcessingAsync(nowUtc - settings.StuckAfter);
        return stuck.Any();
    }

    public async Task<StatementImportProcessingSummary> ProcessPendingAsync(
        DateTime nowUtc,
        DateOnly today,
        StatementImportProcessingSettings settings,
        CancellationToken cancellationToken)
    {
        var recovered = await RecoverStuckJobsAsync(nowUtc, settings);
        var expired = await ExpireOldQueuedJobsAsync(nowUtc, settings);

        int succeeded = 0, failed = 0, retried = 0;

        for (var i = 0; i < settings.MaxJobsPerCycle && !cancellationToken.IsCancellationRequested; i++)
        {
            var job = await _unitOfWork.AccountStatementImports.ClaimNextQueuedAsync(nowUtc);
            if (job is null)
                break;

            var outcome = await ProcessJobAsync(job, today, settings, cancellationToken);
            switch (outcome)
            {
                case JobOutcome.Succeeded: succeeded++; break;
                case JobOutcome.Failed: failed++; break;
                case JobOutcome.Retried: retried++; break;
            }
        }

        var summary = new StatementImportProcessingSummary(recovered, expired, succeeded, failed, retried);
        _processLogger.AddStep("Importações de extrato processadas", new Dictionary<string, object?>
        {
            ["recovered"] = summary.Recovered,
            ["expired"] = summary.Expired,
            ["succeeded"] = summary.Succeeded,
            ["failed"] = summary.Failed,
            ["retried"] = summary.Retried
        });

        return summary;
    }

    // --- Recuperação e expiração ---

    private async Task<int> RecoverStuckJobsAsync(DateTime nowUtc, StatementImportProcessingSettings settings)
    {
        var stuck = await _unitOfWork.AccountStatementImports.GetStuckProcessingAsync(nowUtc - settings.StuckAfter);
        var count = 0;

        foreach (var job in stuck)
        {
            count++;
            job.Attempts++;
            _processLogger.AddWarning("Importação de extrato presa em processamento recuperada", JobData(job));

            if (!await HasAllFilesAsync(job))
                await FailAsync(job, ExpiredFilesMessage);
            else if (job.Attempts >= settings.MaxAttempts)
                await FailAsync(job, TooManyAttemptsMessage);
            else
                await RequeueAsync(job);
        }

        return count;
    }

    private async Task<int> ExpireOldQueuedJobsAsync(DateTime nowUtc, StatementImportProcessingSettings settings)
    {
        var old = await _unitOfWork.AccountStatementImports.GetQueuedCreatedBeforeAsync(nowUtc - settings.QueuedExpiration);
        var count = 0;

        foreach (var job in old)
        {
            count++;
            await FailAsync(job, ExpiredFilesMessage);
        }

        return count;
    }

    // --- Processamento de um job ---

    private enum JobOutcome { Succeeded, Failed, Retried }

    /// <summary>Uma leitura já convertida em itens, com o resultado da conferência de saldos.</summary>
    internal sealed record StatementRead(
        StatementImportDocumentInfo Statement,
        List<StatementImportItem> Items,
        IReadOnlyList<string> Issues,
        BalanceCheck Balance);

    /// <summary>
    /// Conferência <c>saldo inicial + créditos − débitos = saldo final</c>. Sem os dois saldos não se aplica
    /// (<see cref="IsApplicable"/> falso) e a leitura é aceita como está.
    /// </summary>
    internal sealed record BalanceCheck(bool IsApplicable, decimal Divergence)
    {
        public bool Matches => !IsApplicable || Divergence <= BalanceTolerance;
    }

    private async Task<JobOutcome> ProcessJobAsync(
        AccountStatementImport job,
        DateOnly today,
        StatementImportProcessingSettings settings,
        CancellationToken stoppingToken)
    {
        _processLogger.AddStep("Processando importação de extrato", JobData(job));

        try
        {
            var account = await _unitOfWork.Accounts.GetByIdAsync(job.AccountId);
            if (account is null || account.IsDeleted || account.UserId != job.UserId
                || !AccountStatementImportEligibilityService.IsSupportedType(account.Type))
                return await FailAsync(job, AccountNotFoundMessage);

            // O vínculo com o Open Finance pode ter surgido depois do upload: falha sem chamar a IA
            if (await _eligibilityService.IsSyncedByOpenFinanceAsync(job.UserId, account.Id))
                return await FailAsync(job, AccountStatementImportEligibilityService.SyncedAccountMessage);

            var files = (await _unitOfWork.AccountStatementImportFiles.GetByImportAsync(job.UserId, job.Id))
                .OrderBy(f => f.Order)
                .ToList();
            if (files.Count == 0 || files.Count < job.FileCount)
                return await FailAsync(job, ExpiredFilesMessage);

            var (incomeNames, expenseNames) = await GetCategoryNamesForAnalysisAsync(job.UserId);
            var documentFiles = files.Select(f => new StatementDocumentFileDto(f.ContentType, f.Content)).ToList();

            // Planilha: o texto gravado é a própria fonte da conferência de cada item
            var spreadsheet = job.SourceType == StatementImportSourceType.Spreadsheet
                ? SpreadsheetText.Parse(Encoding.UTF8.GetString(files[0].Content))
                : null;

            // Leituras: o modelo padrão até DefaultModelReads vezes enquanto os saldos não conferem; depois, uma
            // leitura com o modelo de contingência. Vale a primeira que conferir; sem os dois saldos, uma leitura só.
            var models = Enumerable.Repeat<string?>(null, Math.Max(1, settings.DefaultModelReads)).ToList();
            if (!string.IsNullOrWhiteSpace(settings.FallbackModel))
                models.Add(settings.FallbackModel);

            StatementRead? best = null;

            using (var jobTimeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken))
            {
                jobTimeout.CancelAfter(settings.JobTimeout);

                for (var read = 1; read <= models.Count; read++)
                {
                    var model = models[read - 1];

                    StatementDocumentAnalysisResultDto analysis;
                    try
                    {
                        analysis = await _analysisService.AnalyzeAsync(
                            new StatementDocumentAnalysisRequestDto(job.SourceType, documentFiles, today, incomeNames, expenseNames, model),
                            jobTimeout.Token);
                    }
                    catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
                    {
                        // Tempo do job esgotado: com uma leitura válida segue com ela; sem nenhuma, falha temporária
                        if (best is not null)
                        {
                            _processLogger.AddWarning("Tempo esgotado nas releituras do extrato; usando a melhor leitura", ReadData(job, read, model));
                            break;
                        }
                        return await RetryOrFailAsync(job, settings, "Tempo de leitura do extrato esgotado");
                    }
                    catch (StatementDocumentAnalysisException ex) when (ex.IsTransient && best is not null)
                    {
                        // Falha temporária numa releitura não descarta a leitura válida já obtida
                        _processLogger.AddWarning("Falha temporária na releitura do extrato; usando a melhor leitura", ReadData(job, read, model));
                        break;
                    }

                    var current = BuildRead(analysis, today, spreadsheet);
                    _processLogger.AddStep("Extrato lido pela IA", AnalysisData(job, analysis, current, read, model));

                    // Leitura sem lançamentos costuma ser leitura ruim: relê
                    if (current.Items.Count == 0)
                        continue;

                    if (best is null || current.Balance.Divergence < best.Balance.Divergence)
                        best = current;

                    if (current.Balance.Matches)
                        break;
                }
            }

            if (best is null)
                return await FailAsync(job, NoItemsMessage);

            job.Statement = best.Statement;
            job.Items = best.Items;
            job.Warnings = BuildWarnings(best, spreadsheet);

            // Regras dos itens, fingerprint, comparação com a conta, seleção padrão e período já importado
            await StatementImportCategorySuggestion.ApplyAsync(_unitOfWork, job.UserId, job.Items, DateTime.UtcNow);
            await _reviewService.ApplyAsync(job, today);

            job.Status = StatementImportStatus.AwaitingReview;
            job.ErrorMessage = null;
            job.ProcessedAt = DateTime.UtcNow;
            job.UpdatedAt = DateTime.UtcNow;
            await _unitOfWork.AccountStatementImports.UpdateAsync(job);
            await DeleteFilesAsync(job);

            _processLogger.AddStep("Importação de extrato pronta para revisão", new Dictionary<string, object?>
            {
                ["importId"] = job.Id,
                ["items"] = job.Items.Count,
                ["new"] = job.Items.Count(i => i.MatchStatus == StatementImportMatchStatus.New),
                ["warnings"] = job.Warnings.Count
            });

            return JobOutcome.Succeeded;
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Desligamento do host: devolve o job para a fila sem contar tentativa
            await RequeueAsync(job);
            throw;
        }
        catch (StatementDocumentAnalysisException ex) when (ex.IsTransient)
        {
            return await RetryOrFailAsync(job, settings, "Falha temporária na leitura do extrato");
        }
        catch (StatementDocumentAnalysisException ex)
        {
            return await FailAsync(job, ex.Message);
        }
        catch (Exception ex)
        {
            // Erro inesperado: tenta de novo, sem expor detalhes ao usuário
            _processLogger.AddError("Erro inesperado ao processar importação de extrato", ex, JobData(job));
            return await RetryOrFailAsync(job, settings, "Erro inesperado no processamento do extrato");
        }
    }

    // --- Montagem de uma leitura ---

    /// <summary>
    /// Converte a resposta da IA em dados do extrato e itens: datas sem ano pelo período do extrato, valor sempre
    /// positivo, descrição limitada, alerta de leitura incerta e, na planilha, a conferência com a linha citada.
    /// Calcula também a conferência de saldos.
    /// </summary>
    internal static StatementRead BuildRead(StatementDocumentAnalysisResultDto analysis, DateOnly today, SpreadsheetContent? spreadsheet)
    {
        var doc = analysis.Statement;
        var periodEnd = ResolveDate(doc.PeriodEnd, null, null, today);
        var periodStart = ResolveDate(doc.PeriodStart, null, periodEnd, today);

        var statement = new StatementImportDocumentInfo
        {
            BankName = Clean(doc.BankName),
            Agency = Clean(doc.Agency),
            AccountNumber = Clean(doc.AccountNumber),
            PeriodStart = periodStart,
            PeriodEnd = periodEnd,
            OpeningBalance = doc.OpeningBalance,
            ClosingBalance = doc.ClosingBalance,
            ClosingBalanceDate = ResolveDate(doc.ClosingBalanceDate, periodStart, periodEnd, today)
        };

        var items = analysis.Items
            .Select(source => BuildItem(source, periodStart, periodEnd, today, spreadsheet))
            .ToList();

        return new StatementRead(statement, items, analysis.Issues, CheckBalance(statement, items));
    }

    private static StatementImportItem BuildItem(
        StatementDocumentItemDto source,
        DateTime? periodStart,
        DateTime? periodEnd,
        DateOnly today,
        SpreadsheetContent? spreadsheet)
    {
        var description = string.Join(' ', source.Description.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (description.Length > MaxDescriptionLength)
            description = description[..MaxDescriptionLength];

        var item = new StatementImportItem
        {
            Date = ResolveDate(source.Date, periodStart, periodEnd, today),
            Description = description,
            Amount = Math.Abs(source.Amount ?? 0m),
            Type = source.Type == TransactionType.Income ? TransactionType.Income : TransactionType.Expense,
            Source = source.Source is null
                ? null
                : new StatementImportSourceReference
                {
                    FileIndex = source.Source.FileIndex,
                    Page = source.Source.Page,
                    Sheet = source.Source.Sheet,
                    Row = source.Source.Row
                },
            CategoryHint = Clean(source.CategoryHint),
            Confidence = source.Confidence
        };

        if (source.Confidence is { } confidence && confidence < LowConfidenceThreshold)
            item.Warnings.Add(StatementImportWarningCode.LowConfidence);

        // Planilha: o texto de origem é exato, então todo item precisa conferir com a linha citada (alerta bloqueante)
        if (spreadsheet is not null
            && !InvoiceImportReviewService.MatchesSpreadsheetRow(item.Source?.Sheet, item.Source?.Row, item.Amount, item.Date, spreadsheet))
            item.Warnings.Add(StatementImportWarningCode.NotFoundInSpreadsheet);

        return item;
    }

    /// <summary>
    /// Conferência dos saldos lidos: saldo inicial + créditos − débitos contra o saldo final (tolerância
    /// <see cref="BalanceTolerance"/>). Sem os dois saldos não se aplica.
    /// </summary>
    internal static BalanceCheck CheckBalance(StatementImportDocumentInfo statement, IReadOnlyList<StatementImportItem> items)
    {
        if (statement.OpeningBalance is not { } opening || statement.ClosingBalance is not { } closing)
            return new BalanceCheck(false, 0m);

        var net = items.Sum(i => i.Type == TransactionType.Income ? i.Amount : -i.Amount);
        return new BalanceCheck(true, Math.Abs(opening + net - closing));
    }

    /// <summary>
    /// Data lida com ano opcional. Sem ano: o ano do fim do período (recuando um ano se a data passar do fim do
    /// período, extrato que vira o ano), ou o do início (avançando um ano se ficar antes dele); sem período, o ano
    /// de hoje, recuando um ano se a data ficar no futuro. Data impossível (ex.: 29/02 em ano comum) vira null.
    /// </summary>
    internal static DateTime? ResolveDate(StatementDocumentDateDto? date, DateTime? periodStart, DateTime? periodEnd, DateOnly today)
    {
        if (date is null)
            return null;

        if (date.Year is { } year)
            return TryDate(year, date.Month, date.Day);

        if (periodEnd is { } end)
        {
            var candidate = TryDate(end.Year, date.Month, date.Day);
            return candidate > end.Date ? TryDate(end.Year - 1, date.Month, date.Day) : candidate;
        }

        if (periodStart is { } start)
        {
            var candidate = TryDate(start.Year, date.Month, date.Day);
            return candidate < start.Date ? TryDate(start.Year + 1, date.Month, date.Day) : candidate;
        }

        var todayDate = today.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var current = TryDate(today.Year, date.Month, date.Day);
        return current > todayDate ? TryDate(today.Year - 1, date.Month, date.Day) : current;
    }

    private static DateTime? TryDate(int year, int month, int day)
    {
        if (year is < 1 or > 9999 || month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(year, month))
            return null;
        return new DateTime(year, month, day, 0, 0, 0, DateTimeKind.Utc);
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>
    /// Alertas gerais da leitura: divergência de saldo depois das releituras, pendências apontadas pela IA e
    /// células cortadas da planilha. Todos informativos.
    /// </summary>
    private static List<StatementImportWarning> BuildWarnings(StatementRead read, SpreadsheetContent? spreadsheet)
    {
        var warnings = new List<StatementImportWarning>();

        if (!read.Balance.Matches)
        {
            warnings.Add(new StatementImportWarning
            {
                Code = StatementImportWarningCode.BalanceMismatch,
                Message = "O saldo inicial mais as entradas e menos as saídas lidas não fecha com o saldo final do extrato " +
                          $"(diferença de {FormatCurrency(read.Balance.Divergence)}). Algum lançamento pode ter sido lido errado " +
                          "ou ficado de fora: confira os valores com o extrato.",
                IsBlocking = false
            });
        }

        warnings.AddRange(read.Issues.Select(issue => new StatementImportWarning
        {
            Code = StatementImportWarningCode.UnreadableContent,
            Message = issue,
            IsBlocking = false
        }));

        if (spreadsheet?.HasTruncatedCells == true)
        {
            warnings.Add(new StatementImportWarning
            {
                Code = StatementImportWarningCode.CellTruncated,
                Message = "Algumas células da planilha tinham mais de 500 caracteres e foram cortadas.",
                IsBlocking = false
            });
        }

        return warnings;
    }

    private static string FormatCurrency(decimal value) =>
        value.ToString("C", CultureInfo.GetCultureInfo("pt-BR"));

    private async Task<JobOutcome> RetryOrFailAsync(AccountStatementImport job, StatementImportProcessingSettings settings, string reason)
    {
        job.Attempts++;
        _processLogger.AddWarning(reason, JobData(job));

        if (job.Attempts >= settings.MaxAttempts)
            return await FailAsync(job, TooManyAttemptsMessage);

        await RequeueAsync(job);
        return JobOutcome.Retried;
    }

    // --- Transições ---

    private async Task RequeueAsync(AccountStatementImport job)
    {
        job.Status = StatementImportStatus.Queued;
        job.ProcessingStartedAt = null;
        job.UpdatedAt = DateTime.UtcNow;
        await _unitOfWork.AccountStatementImports.UpdateAsync(job);
    }

    private async Task<JobOutcome> FailAsync(AccountStatementImport job, string message)
    {
        job.Status = StatementImportStatus.Failed;
        job.ErrorMessage = message;
        job.ProcessedAt = DateTime.UtcNow;
        job.UpdatedAt = DateTime.UtcNow;
        await _unitOfWork.AccountStatementImports.UpdateAsync(job);
        await DeleteFilesAsync(job);

        _processLogger.AddWarning("Importação de extrato falhou", JobData(job));

        return JobOutcome.Failed;
    }

    private async Task<bool> HasAllFilesAsync(AccountStatementImport job)
    {
        var count = await _unitOfWork.AccountStatementImportFiles.CountByImportAsync(job.UserId, job.Id);
        return count > 0 && count >= job.FileCount;
    }

    private async Task DeleteFilesAsync(AccountStatementImport job)
    {
        try
        {
            await _unitOfWork.AccountStatementImportFiles.DeleteByImportAsync(job.UserId, job.Id);
        }
        catch (Exception ex)
        {
            // O índice TTL de 24 h remove o que sobrar
            _processLogger.AddError("Falha ao apagar arquivos da importação de extrato", ex, JobData(job));
        }
    }

    private static Dictionary<string, object?> JobData(AccountStatementImport job) => new()
    {
        ["importId"] = job.Id,
        ["userId"] = job.UserId,
        ["sourceType"] = job.SourceType.ToString(),
        ["fileCount"] = job.FileCount,
        ["attempts"] = job.Attempts,
        ["status"] = job.Status.ToString()
    };

    /// <summary>
    /// Resumo numérico de uma leitura para diagnóstico: só contagens e presença de campos, nunca descrições,
    /// valores, saldos, datas ou dados bancários.
    /// </summary>
    internal static Dictionary<string, object?> AnalysisData(
        AccountStatementImport job,
        StatementDocumentAnalysisResultDto analysis,
        StatementRead read,
        int readNumber = 1,
        string? model = null) => new()
    {
        ["importId"] = job.Id,
        ["read"] = readNumber,
        ["model"] = model ?? "padrão",
        ["items"] = analysis.Items.Count,
        ["itemsWithoutDate"] = read.Items.Count(i => i.Date is null),
        ["itemsWithoutAmount"] = analysis.Items.Count(i => i.Amount is null),
        ["hasPeriod"] = analysis.Statement.PeriodStart is not null || analysis.Statement.PeriodEnd is not null,
        ["hasOpeningBalance"] = analysis.Statement.OpeningBalance is not null,
        ["hasClosingBalance"] = analysis.Statement.ClosingBalance is not null,
        ["issues"] = analysis.Issues.Count,
        ["balanceChecked"] = read.Balance.IsApplicable,
        ["balanceMatches"] = read.Balance.IsApplicable ? read.Balance.Matches : null
    };

    private static Dictionary<string, object?> ReadData(AccountStatementImport job, int read, string? model) => new()
    {
        ["importId"] = job.Id,
        ["read"] = read,
        ["model"] = model ?? "padrão"
    };

    /// <summary>
    /// Categorias ativas de receita e de despesa do usuário, entre as quais a IA escolhe a de cada item pela
    /// direção. Sem nenhuma de um tipo, usa a lista padrão desse tipo.
    /// </summary>
    private async Task<(IReadOnlyList<string> Income, IReadOnlyList<string> Expense)> GetCategoryNamesForAnalysisAsync(string userId)
    {
        var categories = (await _unitOfWork.Categories.GetByUserIdAsync(userId))
            .Where(c => c.UserId == userId && !c.IsDeleted)
            .ToList();

        IReadOnlyList<string> NamesOf(CategoryType type)
        {
            var names = categories.Where(c => c.Type == type).Select(c => c.Name).ToList();
            return names.Count > 0
                ? names
                : DefaultCategorySeed.Categories.Where(c => c.Type == type).Select(c => c.Name).ToList();
        }

        return (NamesOf(CategoryType.Income), NamesOf(CategoryType.Expense));
    }
}
