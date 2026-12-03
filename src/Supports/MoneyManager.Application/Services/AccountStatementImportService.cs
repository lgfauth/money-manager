using Microsoft.Extensions.Logging;
using MongoDB.Bson;
using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.DTOs.Response;
using MoneyManager.Application.Validators;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Exceptions;
using MoneyManager.Domain.Interfaces;

namespace MoneyManager.Application.Services;

/// <summary>
/// Importação de extrato de conta pela API: contas elegíveis, envio (o OFX é lido na própria requisição e o job
/// já nasce em revisão; PDF, imagens e planilha são gravados para o Worker), consulta, lista e descarte. A
/// validação dos arquivos é feita antes, no controller, com <see cref="CreateStatementImportValidator"/>.
/// </summary>
public interface IAccountStatementImportService
{
    /// <summary>
    /// OFX: lê o arquivo, aplica as regras e a comparação com a conta e grava o job em <c>AwaitingReview</c>, sem
    /// guardar o arquivo. PDF, imagens e planilha: normaliza as imagens, converte a planilha em texto, grava os
    /// arquivos e o job em <c>Queued</c>, para o Worker ler com a IA. Lança <see cref="KeyNotFoundException"/> se a
    /// conta não for do usuário, <see cref="StatementImportValidationException"/> se o tipo da conta não aceitar
    /// extrato, <see cref="StatementImportConflictException"/> se a conta for sincronizada pelo Open Finance ou já
    /// tiver uma importação em andamento e <see cref="InvalidStatementFileException"/> se o OFX não puder ser usado;
    /// imagens e planilhas inválidas lançam <see cref="ImageNormalizationException"/>,
    /// <see cref="ImageProcessingUnavailableException"/> e <see cref="InvalidSpreadsheetException"/>.
    /// </summary>
    Task<AccountStatementImportResponseDto> CreateAsync(string userId, CreateStatementImportRequestDto request);

    /// <summary>
    /// Importação do usuário, com o saldo da conta na data do extrato quando em revisão;
    /// <see cref="KeyNotFoundException"/> se não existir ou for de outro usuário.
    /// </summary>
    Task<AccountStatementImportResponseDto> GetByIdAsync(string userId, string importId);

    /// <summary>Importações recentes do usuário, da mais nova para a mais antiga.</summary>
    Task<IReadOnlyList<AccountStatementImportResponseDto>> GetRecentAsync(string userId);

    /// <summary>Contas do usuário que aceitam extrato, com a indicação de sincronizada pelo Open Finance.</summary>
    Task<IReadOnlyList<StatementImportAccountResponseDto>> GetAccountsAsync(string userId);

    /// <summary>
    /// Descarta a importação (só em <c>AwaitingReview</c> ou <c>Failed</c>), sem criar transações.
    /// Outros estados lançam <see cref="StatementImportConflictException"/>.
    /// </summary>
    Task DiscardAsync(string userId, string importId);

    /// <summary>
    /// Confirma a importação: revalida a conta, as categorias, as regras dos itens e a comparação com a conta atual,
    /// cadastra os itens escolhidos (origem <c>statement_import</c>) e marca o job <c>Confirmed</c>. Itens já
    /// cadastrados ou já importados nesse momento são pulados, então repetir após uma falha não duplica nada.
    /// Lança <see cref="StatementImportConflictException"/> (job fora de revisão, confirmação concorrente ou conta
    /// sincronizada) e <see cref="StatementImportValidationException"/> (itens a corrigir), sem criar nada.
    /// </summary>
    Task<AccountStatementImportResponseDto> ConfirmAsync(string userId, string importId, ConfirmStatementImportRequestDto request);
}

public class AccountStatementImportService : IAccountStatementImportService
{
    public const int RecentLimit = 20;

    /// <summary>Origem gravada nas transações criadas pela confirmação.</summary>
    public const string StatementImportSource = "statement_import";

    /// <summary>Janela do histórico usado para sugerir a categoria de cada lançamento.</summary>
    public const int CategoryHistoryDays = StatementImportCategorySuggestion.HistoryDays;

    public const string AccountNotFoundMessage = "Conta não encontrada.";
    public const string ImportNotFoundMessage = "Importação não encontrada.";
    public const string ActiveImportMessage =
        "Já existe um extrato desta conta em processamento. Aguarde a conclusão antes de enviar outro.";
    public const string CannotDiscardMessage =
        "Esta importação não pode ser descartada no estado atual.";
    public const string NotAwaitingReviewMessage =
        "Esta importação não está aguardando revisão; ela pode já ter sido confirmada ou estar em confirmação.";
    public const string InvalidItemsMessage =
        "Alguns lançamentos selecionados precisam de correção antes da importação.";
    public const string NoTransactionsMessage =
        "Nenhum lançamento foi encontrado no extrato. Confira o período escolhido ao exportar o arquivo no banco.";

    // Datas do extrato são do calendário brasileiro
    private const string BrazilTimeZoneId = "E. South America Standard Time";

    private static readonly HashSet<StatementImportStatus> DiscardableStatuses =
        [StatementImportStatus.AwaitingReview, StatementImportStatus.Failed];

    private readonly IUnitOfWork _unitOfWork;
    private readonly IAccountStatementImportEligibilityService _eligibility;
    private readonly IStatementImportReviewService _review;
    private readonly IOfxStatementReader _ofxReader;
    private readonly IImageNormalizationService _imageNormalization;
    private readonly ISpreadsheetTextExtractor _spreadsheetExtractor;
    private readonly ITransactionService _transactions;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<AccountStatementImportService> _logger;

    public AccountStatementImportService(
        IUnitOfWork unitOfWork,
        IAccountStatementImportEligibilityService eligibility,
        IStatementImportReviewService review,
        IOfxStatementReader ofxReader,
        IImageNormalizationService imageNormalization,
        ISpreadsheetTextExtractor spreadsheetExtractor,
        ITransactionService transactions,
        TimeProvider timeProvider,
        ILogger<AccountStatementImportService> logger)
    {
        _unitOfWork = unitOfWork;
        _eligibility = eligibility;
        _review = review;
        _ofxReader = ofxReader;
        _imageNormalization = imageNormalization;
        _spreadsheetExtractor = spreadsheetExtractor;
        _transactions = transactions;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<AccountStatementImportResponseDto> CreateAsync(string userId, CreateStatementImportRequestDto request)
    {
        var account = await GetEligibleAccountAsync(userId, request.AccountId);

        if (await _unitOfWork.AccountStatementImports.GetActiveByAccountAsync(userId, account.Id) is not null)
            throw new StatementImportConflictException(ActiveImportMessage);

        var sourceType = CreateStatementImportValidator.ResolveSourceType(request.Files[0])
                         ?? throw new InvalidOperationException(CreateStatementImportValidator.UnsupportedTypeMessage);

        return sourceType == StatementImportSourceType.Ofx
            ? await CreateFromOfxAsync(userId, account, request)
            : await CreateQueuedAsync(userId, account, sourceType, request);
    }

    private async Task<AccountStatementImportResponseDto> CreateFromOfxAsync(
        string userId, Account account, CreateStatementImportRequestDto request)
    {
        var file = request.Files.Single();
        var statement = _ofxReader.Read(file.Content);
        if (statement.Transactions.Count == 0)
            throw new InvalidStatementFileException(NoTransactionsMessage);

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var job = new AccountStatementImport
        {
            UserId = userId,
            AccountId = account.Id,
            Status = StatementImportStatus.AwaitingReview,
            SourceType = StatementImportSourceType.Ofx,
            FileCount = 1,
            Statement = new StatementImportDocumentInfo
            {
                BankName = statement.BankName ?? statement.BankId,
                Agency = statement.BranchId,
                AccountNumber = statement.AccountId,
                PeriodStart = statement.PeriodStart,
                PeriodEnd = statement.PeriodEnd,
                ClosingBalance = statement.LedgerBalance,
                ClosingBalanceDate = statement.LedgerBalanceDate
            },
            Items = statement.Transactions.Select(ToItem).ToList(),
            ProcessingStartedAt = now,
            ProcessedAt = now,
            CreatedAt = now,
            UpdatedAt = now
        };

        await StatementImportCategorySuggestion.ApplyAsync(_unitOfWork, userId, job.Items, now);
        await _review.ApplyAsync(job, GetBrazilToday());

        await _unitOfWork.AccountStatementImports.AddAsync(job);

        // Sem conteúdo, descrições, valores ou dados bancários no log
        _logger.LogInformation(
            "Importação de extrato {ImportId} criada para o usuário {UserId}: origem {SourceType}, {ItemCount} lançamento(s), {NewCount} novo(s)",
            job.Id, userId, job.SourceType, job.Items.Count,
            job.Items.Count(i => i.MatchStatus == StatementImportMatchStatus.New));

        return await MapWithBalanceAsync(job, account);
    }

    /// <summary>
    /// PDF, imagens ou planilha: grava os arquivos já normalizados (imagens em JPEG ≤ 5 MB, planilha só como texto;
    /// o PDF como veio) e o job em <c>Queued</c>. Os arquivos são gravados antes do job, para o Worker nunca
    /// reservar um job sem arquivos; se o job não puder ser gravado, os arquivos são removidos.
    /// </summary>
    private async Task<AccountStatementImportResponseDto> CreateQueuedAsync(
        string userId, Account account, StatementImportSourceType sourceType, CreateStatementImportRequestDto request)
    {
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var job = new AccountStatementImport
        {
            UserId = userId,
            AccountId = account.Id,
            Status = StatementImportStatus.Queued,
            SourceType = sourceType,
            FileCount = request.Files.Count,
            CreatedAt = now,
            UpdatedAt = now
        };

        var files = request.Files
            .Select((f, index) =>
            {
                var (contentType, content) = sourceType switch
                {
                    StatementImportSourceType.Images => NormalizeImage(f.Content),
                    StatementImportSourceType.Spreadsheet => ConvertSpreadsheet(f.Content),
                    _ => (CreateStatementImportValidator.NormalizeContentType(f.ContentType), f.Content)
                };

                return new AccountStatementImportFile
                {
                    UserId = userId,
                    ImportId = job.Id,
                    Order = index,
                    ContentType = contentType,
                    SizeBytes = content.LongLength,
                    Content = content,
                    CreatedAt = now
                };
            })
            .ToList();

        await _unitOfWork.AccountStatementImportFiles.AddManyAsync(files);
        try
        {
            await _unitOfWork.AccountStatementImports.AddAsync(job);
        }
        catch
        {
            await DeleteFilesQuietlyAsync(userId, job.Id);
            throw;
        }

        // Sem conteúdo, nomes de arquivo ou dados bancários no log
        _logger.LogInformation(
            "Importação de extrato {ImportId} criada para o usuário {UserId}: origem {SourceType}, {FileCount} arquivo(s), {TotalBytes} bytes, na fila do Worker",
            job.Id, userId, job.SourceType, job.FileCount, files.Sum(f => f.SizeBytes));

        return MapToDto(job);
    }

    private (string ContentType, byte[] Content) NormalizeImage(byte[] content)
    {
        var image = _imageNormalization.Normalize(content);
        return (image.ContentType, image.Content);
    }

    private (string ContentType, byte[] Content) ConvertSpreadsheet(byte[] content)
    {
        var spreadsheet = _spreadsheetExtractor.Extract(content);
        return (SpreadsheetText.ContentType, System.Text.Encoding.UTF8.GetBytes(SpreadsheetText.Format(spreadsheet)));
    }

    public async Task<AccountStatementImportResponseDto> GetByIdAsync(string userId, string importId)
    {
        var job = await _unitOfWork.AccountStatementImports.GetByIdForUserAsync(userId, importId)
                  ?? throw new KeyNotFoundException(ImportNotFoundMessage);

        if (job.Status != StatementImportStatus.AwaitingReview || job.Statement?.ClosingBalance is null)
            return MapToDto(job);

        var account = await _unitOfWork.Accounts.GetByIdAsync(job.AccountId);
        return account is null || account.IsDeleted || account.UserId != userId
            ? MapToDto(job)
            : await MapWithBalanceAsync(job, account);
    }

    public async Task<IReadOnlyList<AccountStatementImportResponseDto>> GetRecentAsync(string userId)
    {
        var jobs = await _unitOfWork.AccountStatementImports.GetRecentByUserAsync(userId, RecentLimit);
        return jobs
            .Where(j => j.UserId == userId && !j.IsDeleted)
            .Select(MapToDto)
            .ToList();
    }

    public async Task<IReadOnlyList<StatementImportAccountResponseDto>> GetAccountsAsync(string userId)
    {
        var accounts = await _eligibility.GetAccountsAsync(userId);
        return accounts
            .Select(a => new StatementImportAccountResponseDto
            {
                Id = a.Account.Id,
                Name = a.Account.Name,
                Type = a.Account.Type.ToString(),
                Color = a.Account.Color,
                Balance = a.Account.Balance,
                IsSyncedByOpenFinance = a.IsSyncedByOpenFinance,
                BlockedReason = a.IsSyncedByOpenFinance ? AccountStatementImportEligibilityService.SyncedAccountMessage : null
            })
            .ToList();
    }

    public async Task DiscardAsync(string userId, string importId)
    {
        var job = await _unitOfWork.AccountStatementImports.GetByIdForUserAsync(userId, importId)
                  ?? throw new KeyNotFoundException(ImportNotFoundMessage);

        if (!DiscardableStatuses.Contains(job.Status))
            throw new StatementImportConflictException(CannotDiscardMessage);

        job.Status = StatementImportStatus.Discarded;
        job.IsDeleted = true;
        job.UpdatedAt = _timeProvider.GetUtcNow().UtcDateTime;

        try
        {
            // Versão otimista: se o Worker, uma confirmação ou outra aba mudou o job no meio, nada é sobrescrito
            await _unitOfWork.AccountStatementImports.UpdateAsync(job);
        }
        catch (ConcurrencyException)
        {
            throw new StatementImportConflictException(CannotDiscardMessage);
        }

        // Em AwaitingReview/Failed os arquivos já foram apagados (o OFX nunca é gravado); a remoção só cobre sobras
        await DeleteFilesQuietlyAsync(userId, job.Id);

        _logger.LogInformation("Importação de extrato {ImportId} descartada pelo usuário {UserId}", job.Id, userId);
    }

    public async Task<AccountStatementImportResponseDto> ConfirmAsync(
        string userId, string importId, ConfirmStatementImportRequestDto request)
    {
        var job = await _unitOfWork.AccountStatementImports.GetByIdForUserAsync(userId, importId)
                  ?? throw new KeyNotFoundException(ImportNotFoundMessage);

        if (job.Status != StatementImportStatus.AwaitingReview)
            throw new StatementImportConflictException(NotAwaitingReviewMessage);

        // 1. Conta atual: do usuário, de tipo aceito e não sincronizada
        var account = await GetEligibleAccountAsync(userId, job.AccountId);

        // 2. Itens com as edições do usuário, numa cópia: o job só muda se a confirmação terminar
        var working = CloneForConfirmation(job);
        var byId = working.Items.ToDictionary(i => i.Id, StringComparer.Ordinal);
        var errors = new List<string>();
        var chosen = new List<StatementImportItem>();

        foreach (var edit in request.Items)
        {
            if (!byId.TryGetValue(edit.Id, out var item))
            {
                errors.Add("Um dos lançamentos enviados não pertence a esta importação.");
                continue;
            }

            ApplyEdit(item, edit);
            chosen.Add(item);
        }

        await ValidateCategoriesAsync(userId, chosen, errors);
        if (errors.Count > 0)
            throw new StatementImportValidationException(InvalidItemsMessage, errors.Distinct().ToList());

        // 3. Regras dos itens e comparação com as transações atuais da conta
        await _review.ApplyAsync(working, GetBrazilToday());

        var toCreate = new List<StatementImportItem>();
        var skipped = 0;
        foreach (var item in chosen)
        {
            if (StatementImportReviewService.IsReadOnly(item))
            {
                skipped++;
                continue;
            }

            var blocking = item.Warnings.Where(StatementImportReviewService.IsBlocking).Distinct().ToList();
            if (blocking.Count > 0)
                errors.Add($"{DescribeItem(item)}: {string.Join("; ", blocking.Select(DescribeWarning))}.");
            else
                toCreate.Add(item);
        }

        if (errors.Count > 0)
            throw new StatementImportValidationException(InvalidItemsMessage, errors);

        // 4. Troca atômica AwaitingReview → Confirming: duplo clique, outra aba ou nova confirmação recebem 409
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        if (!await _unitOfWork.AccountStatementImports.TryStartConfirmingAsync(userId, job.Id, job.Version, now))
            throw new StatementImportConflictException(NotAwaitingReviewMessage);

        job.Status = StatementImportStatus.Confirming;
        job.UpdatedAt = now;
        job.Version++;

        // 5. Cadastro pelo TransactionService (mantém a atualização do saldo)
        var originalItems = job.Items;
        var originalWarnings = job.Warnings;
        var netAmount = 0m;
        try
        {
            foreach (var item in toCreate)
            {
                await _transactions.CreateAsync(userId, BuildTransactionRequest(job, item));
                netAmount += item.Type == TransactionType.Income ? item.Amount : -item.Amount;
            }

            var confirmedAt = _timeProvider.GetUtcNow().UtcDateTime;
            job.Status = StatementImportStatus.Confirmed;
            job.ConfirmedAt = confirmedAt;
            job.UpdatedAt = confirmedAt;
            job.Items = working.Items;
            job.Warnings = working.Warnings;
            job.Result = new StatementImportConfirmationResult
            {
                CreatedCount = toCreate.Count,
                SkippedCount = skipped,
                NetAmount = netAmount
            };
            await _unitOfWork.AccountStatementImports.UpdateAsync(job);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "Falha ao confirmar a importação de extrato {ImportId}; ela volta para revisão",
                job.Id);
            job.Items = originalItems;
            job.Warnings = originalWarnings;
            job.Result = null;
            job.ConfirmedAt = null;
            await RevertToReviewAsync(job);
            throw;
        }

        // Sem descrições, valores ou dados bancários no log
        _logger.LogInformation(
            "Importação de extrato {ImportId} confirmada pelo usuário {UserId}: {CreatedCount} lançamento(s) criado(s), {SkippedCount} pulado(s)",
            job.Id, userId, toCreate.Count, skipped);

        return MapToDto(job);
    }

    /// <summary>
    /// Conta do usuário, não excluída, de tipo aceito e não sincronizada pelo Open Finance.
    /// </summary>
    private async Task<Account> GetEligibleAccountAsync(string userId, string accountId)
    {
        if (!ObjectId.TryParse(accountId, out _))
            throw new KeyNotFoundException(AccountNotFoundMessage);

        var account = await _unitOfWork.Accounts.GetByIdAsync(accountId);
        if (account is null || account.IsDeleted || account.UserId != userId)
            throw new KeyNotFoundException(AccountNotFoundMessage);

        if (!AccountStatementImportEligibilityService.IsSupportedType(account.Type))
            throw new StatementImportValidationException(AccountStatementImportEligibilityService.UnsupportedAccountTypeMessage);

        if (await _eligibility.IsSyncedByOpenFinanceAsync(userId, account.Id))
            throw new StatementImportConflictException(AccountStatementImportEligibilityService.SyncedAccountMessage);

        return account;
    }

    /// <summary>
    /// Lançamento do OFX como item: valor sempre positivo; negativo é débito (despesa), positivo é crédito
    /// (receita). Valor zero fica como despesa de valor zero, para a regra de valor inválido bloqueá-lo.
    /// </summary>
    private static StatementImportItem ToItem(OfxStatementTransaction transaction) => new()
    {
        Date = transaction.Date,
        Description = transaction.Description,
        Amount = Math.Abs(transaction.Amount),
        Type = transaction.Amount > 0 ? TransactionType.Income : TransactionType.Expense,
        BankTransactionId = string.IsNullOrWhiteSpace(transaction.FitId) ? null : transaction.FitId.Trim()
    };

    /// <summary>Cópia do job com itens e alertas próprios, para revalidar sem alterar o original.</summary>
    private static AccountStatementImport CloneForConfirmation(AccountStatementImport job) => new()
    {
        Id = job.Id,
        UserId = job.UserId,
        AccountId = job.AccountId,
        Status = job.Status,
        SourceType = job.SourceType,
        Statement = job.Statement,
        Warnings = job.Warnings
            .Select(w => new StatementImportWarning { Code = w.Code, Message = w.Message, IsBlocking = w.IsBlocking })
            .ToList(),
        Items = job.Items.Select(CloneItem).ToList(),
        Version = job.Version
    };

    private static StatementImportItem CloneItem(StatementImportItem i) => new()
    {
        Id = i.Id,
        Date = i.Date,
        Description = i.Description,
        Amount = i.Amount,
        Type = i.Type,
        BankTransactionId = i.BankTransactionId,
        Source = i.Source,
        CategoryHint = i.CategoryHint,
        CategoryId = i.CategoryId,
        Confidence = i.Confidence,
        Warnings = [.. i.Warnings],
        MatchStatus = i.MatchStatus,
        MatchedTransaction = i.MatchedTransaction,
        IsSelectedByDefault = i.IsSelectedByDefault,
        // O fingerprint da leitura é mantido mesmo com o item editado: a reimportação continua detectada
        Fingerprint = i.Fingerprint
    };

    private static void ApplyEdit(StatementImportItem item, ConfirmStatementImportItemRequestDto edit)
    {
        item.Date = edit.Date is { } date ? DateTime.SpecifyKind(date.Date, DateTimeKind.Utc) : null;
        item.Description = (edit.Description ?? string.Empty).Trim();
        item.Amount = edit.Amount;
        item.Type = string.Equals(edit.Type, nameof(TransactionType.Income), StringComparison.Ordinal)
            ? TransactionType.Income
            : TransactionType.Expense;
        item.CategoryId = string.IsNullOrWhiteSpace(edit.CategoryId) ? null : edit.CategoryId;
    }

    /// <summary>Categoria do item: do usuário, não excluída e do mesmo tipo (receita ou despesa).</summary>
    private async Task ValidateCategoriesAsync(string userId, List<StatementImportItem> items, List<string> errors)
    {
        if (!items.Any(i => i.CategoryId is not null))
            return;

        var categories = (await _unitOfWork.Categories.GetByUserIdAsync(userId))
            .Where(c => c.UserId == userId && !c.IsDeleted)
            .ToDictionary(c => c.Id, c => c.Type, StringComparer.Ordinal);

        foreach (var item in items.Where(i => i.CategoryId is not null))
        {
            if (!categories.TryGetValue(item.CategoryId!, out var type))
                errors.Add($"{DescribeItem(item)}: categoria não encontrada.");
            else if (type != ToCategoryType(item.Type))
                errors.Add(item.Type == TransactionType.Income
                    ? $"{DescribeItem(item)}: escolha uma categoria de receita."
                    : $"{DescribeItem(item)}: escolha uma categoria de despesa.");
        }
    }

    private static CreateTransactionRequestDto BuildTransactionRequest(AccountStatementImport job, StatementImportItem item) => new()
    {
        AccountId = job.AccountId,
        CategoryId = item.CategoryId,
        Type = item.Type,
        Amount = item.Amount,
        Date = DateTime.SpecifyKind(item.Date!.Value.Date, DateTimeKind.Utc),
        Description = item.Description,
        Status = TransactionStatus.Completed,
        Source = StatementImportSource,
        // Mesmo job + item → mesmo id de requisição: uma nova tentativa devolve a transação já criada
        ClientRequestId = $"statement-import:{job.Id}:{item.Id}",
        StatementImportId = job.Id,
        ImportFingerprint = item.Fingerprint
    };

    private async Task RevertToReviewAsync(AccountStatementImport job)
    {
        try
        {
            job.Status = StatementImportStatus.AwaitingReview;
            job.UpdatedAt = _timeProvider.GetUtcNow().UtcDateTime;
            await _unitOfWork.AccountStatementImports.UpdateAsync(job);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Não foi possível devolver a importação de extrato {ImportId} para revisão", job.Id);
        }
    }

    private static string DescribeItem(StatementImportItem item)
    {
        var description = string.IsNullOrWhiteSpace(item.Description) ? "Lançamento sem descrição" : item.Description;
        return item.Date is { } date ? $"{description} ({date:dd/MM})" : description;
    }

    private static string DescribeWarning(StatementImportWarningCode code) => code switch
    {
        StatementImportWarningCode.MissingDate => "informe a data",
        StatementImportWarningCode.MissingDescription => "informe a descrição",
        StatementImportWarningCode.InvalidAmount => "o valor deve ser maior que zero",
        StatementImportWarningCode.FutureDate => "a data não pode ser futura",
        StatementImportWarningCode.OutOfAllowedPeriod =>
            $"lançamentos com mais de {StatementImportReviewService.MaxDaysInPast} dias não podem ser importados",
        StatementImportWarningCode.NotFoundInSpreadsheet => "o lançamento não foi encontrado na planilha",
        _ => "o lançamento precisa de correção"
    };

    private static CategoryType ToCategoryType(TransactionType type) =>
        StatementImportCategorySuggestion.ToCategoryType(type);

    private DateOnly GetBrazilToday()
    {
        var brazilNow = TimeZoneInfo.ConvertTime(_timeProvider.GetUtcNow(), TimeZoneInfo.FindSystemTimeZoneById(BrazilTimeZoneId));
        return DateOnly.FromDateTime(brazilNow.DateTime);
    }

    private async Task<AccountStatementImportResponseDto> MapWithBalanceAsync(AccountStatementImport job, Account account)
    {
        var dto = MapToDto(job);
        dto.AccountBalanceAtStatementDate = await _review.GetAccountBalanceAtStatementDateAsync(job, account);
        return dto;
    }

    private async Task DeleteFilesQuietlyAsync(string userId, string importId)
    {
        try
        {
            await _unitOfWork.AccountStatementImportFiles.DeleteByImportAsync(userId, importId);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex,
                "Não foi possível remover os arquivos da importação de extrato {ImportId}; o TTL de 24 horas fará a limpeza",
                importId);
        }
    }

    internal static AccountStatementImportResponseDto MapToDto(AccountStatementImport job) => new()
    {
        Id = job.Id,
        AccountId = job.AccountId,
        Status = job.Status.ToString(),
        SourceType = job.SourceType.ToString(),
        FileCount = job.FileCount,
        ErrorMessage = job.ErrorMessage,
        Statement = job.Statement is null
            ? null
            : new StatementImportDocumentInfoResponseDto
            {
                BankName = job.Statement.BankName,
                Agency = job.Statement.Agency,
                AccountNumber = job.Statement.AccountNumber,
                PeriodStart = job.Statement.PeriodStart,
                PeriodEnd = job.Statement.PeriodEnd,
                OpeningBalance = job.Statement.OpeningBalance,
                ClosingBalance = job.Statement.ClosingBalance,
                ClosingBalanceDate = job.Statement.ClosingBalanceDate
            },
        Warnings = job.Warnings
            .Select(w => new StatementImportWarningResponseDto
            {
                Code = w.Code.ToString(),
                Message = w.Message,
                IsBlocking = w.IsBlocking
            })
            .ToList(),
        Items = job.Items.Select(MapItem).ToList(),
        Result = job.Result is null
            ? null
            : new StatementImportConfirmationResultResponseDto
            {
                CreatedCount = job.Result.CreatedCount,
                SkippedCount = job.Result.SkippedCount,
                NetAmount = job.Result.NetAmount
            },
        CreatedAt = job.CreatedAt,
        UpdatedAt = job.UpdatedAt,
        ProcessedAt = job.ProcessedAt,
        ConfirmedAt = job.ConfirmedAt,
        Version = job.Version
    };

    private static StatementImportItemResponseDto MapItem(StatementImportItem item) => new()
    {
        Id = item.Id,
        Date = item.Date,
        Description = item.Description,
        Amount = item.Amount,
        Type = item.Type.ToString(),
        Source = item.Source is null
            ? null
            : new StatementImportSourceResponseDto
            {
                FileIndex = item.Source.FileIndex,
                Page = item.Source.Page,
                Sheet = item.Source.Sheet,
                Row = item.Source.Row
            },
        CategoryHint = item.CategoryHint,
        CategoryId = item.CategoryId,
        Confidence = item.Confidence,
        Warnings = item.Warnings
            .Select(code => new StatementImportItemWarningResponseDto
            {
                Code = code.ToString(),
                IsBlocking = StatementImportReviewService.IsBlocking(code)
            })
            .ToList(),
        MatchStatus = item.MatchStatus.ToString(),
        MatchedTransaction = item.MatchedTransaction is null
            ? null
            : new StatementImportMatchedTransactionResponseDto
            {
                TransactionId = item.MatchedTransaction.TransactionId,
                Date = item.MatchedTransaction.Date,
                Description = item.MatchedTransaction.Description,
                Amount = item.MatchedTransaction.Amount,
                Type = item.MatchedTransaction.Type.ToString()
            },
        IsSelectedByDefault = item.IsSelectedByDefault,
        IsReadOnly = StatementImportReviewService.IsReadOnly(item)
    };
}
