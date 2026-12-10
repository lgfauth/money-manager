using System.Text;
using Microsoft.Extensions.Logging;
using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.DTOs.Response;
using MoneyManager.Application.Services;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Exceptions;
using MoneyManager.Domain.Interfaces;
using MoneyManager.Infrastructure.Services.Statements;
using NSubstitute;
using Xunit;

namespace MoneyManager.Tests.Application.Services;

/// <summary>
/// Importação de fatura em OFX de ponta a ponta no serviço: leitor OFX e revisão reais, repositórios simulados.
/// OFX sintético no formato do Nubank (nunca arquivos reais). Hoje é 09/11/2026 e o cartão fecha no dia 3.
/// </summary>
public class CreditCardInvoiceImportOfxTests
{
    private const string UserId = "user-1";
    private const string CardId = "64b7f0c2a1b2c3d4e5f60718";

    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly ICreditCardRepository _cards = Substitute.For<ICreditCardRepository>();
    private readonly ICreditCardInvoiceImportRepository _imports = Substitute.For<ICreditCardInvoiceImportRepository>();
    private readonly ICreditCardInvoiceImportFileRepository _files = Substitute.For<ICreditCardInvoiceImportFileRepository>();
    private readonly ICreditCardTransactionRepository _existingTransactions = Substitute.For<ICreditCardTransactionRepository>();
    private readonly ICreditCardInvoiceRepository _invoices = Substitute.For<ICreditCardInvoiceRepository>();
    private readonly IRepository<Category> _categories = Substitute.For<IRepository<Category>>();
    private readonly IUserRepository _users = Substitute.For<IUserRepository>();
    private readonly ICreditCardImportEligibilityService _eligibility = Substitute.For<ICreditCardImportEligibilityService>();
    private readonly ICreditCardTransactionService _transactions = Substitute.For<ICreditCardTransactionService>();
    private readonly List<CreateCreditCardTransactionRequestDto> _createdRequests = [];
    private readonly List<CreditCardTransaction> _existing = [];
    private readonly CreditCardInvoiceImportService _service;
    private CreditCardInvoiceImport? _savedJob;

    public CreditCardInvoiceImportOfxTests()
    {
        _unitOfWork.CreditCards.Returns(_cards);
        _unitOfWork.CreditCardInvoiceImports.Returns(_imports);
        _unitOfWork.CreditCardInvoiceImportFiles.Returns(_files);
        _unitOfWork.CreditCardTransactions.Returns(_existingTransactions);
        _unitOfWork.CreditCardInvoices.Returns(_invoices);
        _unitOfWork.Categories.Returns(_categories);
        _unitOfWork.Users.Returns(_users);

        _cards.GetByIdAsync(CardId).Returns(new CreditCard { Id = CardId, UserId = UserId, Name = "Nubank", ClosingDay = 3, BillingDueDay = 10 });
        _existingTransactions.GetByCardAsync(UserId, CardId).Returns(_ => _existing.ToList());
        _existingTransactions.GetByUserAsync(UserId).Returns(_ => _existing.ToList());
        _categories.GetByUserIdAsync(UserId).Returns([]);
        _imports.AddAsync(Arg.Any<CreditCardInvoiceImport>()).Returns(ci =>
        {
            _savedJob = ci.Arg<CreditCardInvoiceImport>();
            return _savedJob;
        });
        _imports.GetByIdForUserAsync(UserId, Arg.Any<string>()).Returns(_ => _savedJob);
        _transactions.CreateAsync(UserId, Arg.Do<CreateCreditCardTransactionRequestDto>(r => _createdRequests.Add(r)))
            .Returns(ci => (IEnumerable<CreditCardTransactionResponseDto>)
            [
                new CreditCardTransactionResponseDto
                {
                    Id = $"tx-{_createdRequests.Count}",
                    InvoiceId = $"inv-{ci.ArgAt<CreateCreditCardTransactionRequestDto>(1).TargetReferenceMonth}"
                }
            ]);

        _service = new CreditCardInvoiceImportService(
            _unitOfWork,
            _eligibility,
            new InvoiceImportReviewService(_unitOfWork),
            _transactions,
            Substitute.For<IImageNormalizationService>(),
            Substitute.For<ISpreadsheetTextExtractor>(),
            new OfxCreditCardStatementReader(),
            new FixedTimeProvider(new DateTimeOffset(2026, 11, 9, 15, 0, 0, TimeSpan.Zero)),
            Substitute.For<ILogger<CreditCardInvoiceImportService>>());
    }

    // --- Helpers ---

    private static string Tx(string type, string date, string amount, string fitId, string memo) =>
        $"<STMTTRN>\n<TRNTYPE>{type}</TRNTYPE>\n<DTPOSTED>{date}000000[-3:BRT]</DTPOSTED>\n" +
        $"<TRNAMT>{amount}</TRNAMT>\n<FITID>{fitId}</FITID>\n<MEMO>{memo}</MEMO>\n</STMTTRN>\n";

    private static string Invoice(string transactions) =>
        "OFXHEADER:100\nDATA:OFXSGML\nVERSION:102\nSECURITY:NONE\nENCODING:USASCII\nCHARSET:1252\n" +
        "COMPRESSION:NONE\nOLDFILEUID:NONE\nNEWFILEUID:NONE\n\n" +
        "<OFX>\n<SIGNONMSGSRSV1><SONRS><STATUS><CODE>0</CODE></STATUS>" +
        "<FI><ORG>NU PAGAMENTOS S.A.</ORG><FID>260</FID></FI></SONRS></SIGNONMSGSRSV1>\n" +
        "<CREDITCARDMSGSRSV1><CCSTMTTRNRS><CCSTMTRS><CURDEF>BRL</CURDEF>" +
        "<CCACCTFROM><ACCTID>0f6c2b1e-1111-2222-3333-444455556666</ACCTID></CCACCTFROM>\n" +
        "<BANKTRANLIST><DTSTART>20261003</DTSTART><DTEND>20261103</DTEND>\n" + transactions + "</BANKTRANLIST>\n" +
        "<LEDGERBAL><BALAMT>-100.00</BALAMT><DTASOF>20261103</DTASOF></LEDGERBAL>" +
        "</CCSTMTRS></CCSTMTTRNRS></CREDITCARDMSGSRSV1>\n</OFX>\n";

    // Fatura que fecha em 03/11/2026 (já fechada): parcela, pagamento, compras repetidas e estorno
    private static string ClosedInvoice() => Invoice(
        Tx("DEBIT", "20261003", "-120.50", "a1", "Pg *Anhanguera Educaci - Parcela 9/10") +
        Tx("CREDIT", "20261010", "350.00", "a2", "Pagamento recebido") +
        Tx("DEBIT", "20261020", "-29.90", "a3", "Pix no Crédito") +
        Tx("DEBIT", "20261020", "-29.90", "a4", "Pix no Crédito") +
        Tx("CREDIT", "20261025", "10.30", "a5", "Estorno Loja X") +
        Tx("DEBIT", "20261102", "-45.00", "a6", "Padaria"));

    private static CreateInvoiceImportRequestDto Request(string ofx, string fileName = "Nubank_2026-11-10.ofx") => new()
    {
        CreditCardId = CardId,
        Files =
        [
            new InvoiceImportUploadFileRequestDto
            {
                FileName = fileName, ContentType = "application/octet-stream", Content = Encoding.UTF8.GetBytes(ofx)
            }
        ]
    };

    private async Task AssertNothingCreatedAsync()
    {
        await _files.DidNotReceive().AddManyAsync(Arg.Any<IEnumerable<CreditCardInvoiceImportFile>>());
        await _imports.DidNotReceive().AddAsync(Arg.Any<CreditCardInvoiceImport>());
    }

    private static ConfirmInvoiceImportRequestDto ConfirmAll(CreditCardInvoiceImport job) => new()
    {
        SelectedHolders = [],
        Items = job.Items
            .Where(i => i.IsSelectedByDefault)
            .Select(i => new ConfirmInvoiceImportItemRequestDto
            {
                Id = i.Id,
                Date = i.Date,
                Description = i.Description,
                Amount = i.Amount,
                CategoryId = i.CategoryId,
                InstallmentNumber = i.InstallmentNumber,
                TotalInstallments = i.TotalInstallments
            })
            .ToList()
    };

    // --- Criação ---

    [Fact]
    public async Task CreateAsync_WithOfx_ShouldCreateJobAwaitingReviewWithoutFilesOrWorker()
    {
        // Act
        var result = await _service.CreateAsync(UserId, Request(ClosedInvoice()));

        // Assert
        Assert.Equal("AwaitingReview", result.Status);
        await _files.DidNotReceive().AddManyAsync(Arg.Any<IEnumerable<CreditCardInvoiceImportFile>>());
        var job = Assert.IsType<CreditCardInvoiceImport>(_savedJob);
        Assert.Equal(result.Id, job.Id);
        Assert.Equal(InvoiceImportStatus.AwaitingReview, job.Status);
        Assert.Equal(InvoiceImportSourceType.Ofx, job.SourceType);
        Assert.Equal(1, job.FileCount);
        Assert.Equal(0, job.Attempts);
        Assert.NotNull(job.ProcessingStartedAt);
        Assert.NotNull(job.ProcessedAt);
        Assert.Equal("2026-11", job.ReferenceMonth);
        Assert.Equal(new DateTime(2026, 11, 3), job.Invoice!.ClosingDate);
        Assert.Equal("NU PAGAMENTOS S.A.", job.Invoice.Issuer);
        Assert.Empty(job.Holders);
    }

    [Fact]
    public async Task CreateAsync_WithOfx_ShouldConvertItemsAndAddInformationalWarnings()
    {
        // Act
        await _service.CreateAsync(UserId, Request(ClosedInvoice()));

        // Assert
        var job = _savedJob!;
        Assert.Equal(5, job.Items.Count); // pagamento ignorado
        Assert.DoesNotContain(job.Items, i => i.Description.Contains("Pagamento"));
        Assert.Equal(2, job.Items.Count(i => i.Description == "Pix no Crédito" && i.Amount == 29.90m));
        Assert.Equal(2, job.Items.Where(i => i.Description == "Pix no Crédito").Select(i => i.Fingerprint).Distinct().Count());
        Assert.Equal(CreditCardTransactionType.Refund, job.Items.Single(i => i.Description == "Estorno Loja X").Type);
        var installment = job.Items.Single(i => i.InstallmentNumber == 9);
        Assert.Equal("Pg *Anhanguera Educaci", installment.Description);
        Assert.Equal(10, installment.TotalInstallments);
        // 120,50 + 29,90 + 29,90 − 10,30 (estorno) + 45,00
        Assert.Equal(215.00m, job.Items.Sum(i => i.Type == CreditCardTransactionType.Refund ? -i.Amount : i.Amount));

        Assert.Contains(job.Warnings, w => w.Code == InvoiceImportWarningCode.HolderNotInformed && !w.IsBlocking);
        Assert.Contains(job.Warnings, w => w.Code == InvoiceImportWarningCode.ClosingDateCalculated && !w.IsBlocking);
        Assert.DoesNotContain(job.Warnings, w => w.Code == InvoiceImportWarningCode.InvoiceNotClosed);
    }

    [Fact]
    public async Task CreateAsync_WithOfxBeforeClosing_ShouldCreateWithNotClosedWarning()
    {
        // Arrange — compras depois do fechamento de 03/11: fatura que fecha em 03/12, depois de hoje
        var ofx = Invoice(Tx("DEBIT", "20261105", "-50.00", "b1", "Mercado") + Tx("DEBIT", "20261108", "-20.00", "b2", "Uber"));

        // Act
        var result = await _service.CreateAsync(UserId, Request(ofx));

        // Assert
        Assert.Equal("AwaitingReview", result.Status);
        Assert.Equal("2026-12", _savedJob!.ReferenceMonth);
        Assert.Contains(_savedJob.Warnings, w => w.Code == InvoiceImportWarningCode.InvoiceNotClosed && !w.IsBlocking);
        Assert.All(_savedJob.Items, i => Assert.True(i.IsSelectedByDefault));
    }

    [Theory]
    [InlineData("qualquer coisa", OfxCreditCardStatementReader.InvalidFileMessage)]
    [InlineData("OFXHEADER:100\n\n<OFX><BANKMSGSRSV1><STMTTRNRS><STMTRS><BANKTRANLIST></BANKTRANLIST></STMTRS></STMTTRNRS></BANKMSGSRSV1></OFX>",
        OfxCreditCardStatementReader.BankStatementMessage)]
    public async Task CreateAsync_WithInvalidOrBankOfx_ShouldThrowWithoutCreatingJob(string content, string message)
    {
        // Act
        var ex = await Assert.ThrowsAsync<InvalidInvoiceFileException>(() => _service.CreateAsync(UserId, Request(content)));

        // Assert
        Assert.Equal(message, ex.Message);
        await AssertNothingCreatedAsync();
    }

    [Fact]
    public async Task CreateAsync_WithOfxWithoutTransactions_ShouldThrowWithoutCreatingJob()
    {
        // Act
        var ex = await Assert.ThrowsAsync<InvalidInvoiceFileException>(() => _service.CreateAsync(UserId, Request(Invoice(""))));

        // Assert
        Assert.Equal(OfxCreditCardStatementReader.NoTransactionsMessage, ex.Message);
        await AssertNothingCreatedAsync();
    }

    [Fact]
    public async Task CreateAsync_WithOfxWithOnlyPayments_ShouldThrowWithoutCreatingJob()
    {
        // Act
        var ex = await Assert.ThrowsAsync<InvalidInvoiceFileException>(() =>
            _service.CreateAsync(UserId, Request(Invoice(Tx("CREDIT", "20261010", "350.00", "a1", "Pagamento recebido")))));

        // Assert
        Assert.Equal(CreditCardInvoiceImportService.OfxOnlyPaymentsMessage, ex.Message);
        await AssertNothingCreatedAsync();
    }

    [Fact]
    public async Task CreateAsync_WithOfxWithoutDates_ShouldThrowWithoutCreatingJob()
    {
        // Arrange
        var ofx = Invoice("<STMTTRN><TRNTYPE>DEBIT</TRNTYPE><TRNAMT>-10.00</TRNAMT><MEMO>Loja</MEMO></STMTTRN>\n");

        // Act
        var ex = await Assert.ThrowsAsync<InvalidInvoiceFileException>(() => _service.CreateAsync(UserId, Request(ofx)));

        // Assert
        Assert.Equal(CreditCardInvoiceImportService.OfxWithoutDatesMessage, ex.Message);
        await AssertNothingCreatedAsync();
    }

    [Fact]
    public async Task CreateAsync_WithOfxForOtherUsersCard_ShouldThrowNotFound()
    {
        // Arrange
        _cards.GetByIdAsync(CardId).Returns(new CreditCard { Id = CardId, UserId = "other-user", ClosingDay = 3 });

        // Act & Assert
        await Assert.ThrowsAsync<KeyNotFoundException>(() => _service.CreateAsync(UserId, Request(ClosedInvoice())));
        await AssertNothingCreatedAsync();
    }

    [Fact]
    public async Task CreateAsync_WithOfxForSyncedCard_ShouldThrowConflict()
    {
        // Arrange
        _eligibility.IsSyncedByOpenFinanceAsync(UserId, CardId).Returns(true);

        // Act & Assert
        await Assert.ThrowsAsync<InvoiceImportConflictException>(() => _service.CreateAsync(UserId, Request(ClosedInvoice())));
        await AssertNothingCreatedAsync();
    }

    [Fact]
    public async Task CreateAsync_WithOfxWhileAnotherImportIsActive_ShouldThrowConflict()
    {
        // Arrange
        _imports.GetActiveByCardAsync(UserId, CardId).Returns(new CreditCardInvoiceImport { Status = InvoiceImportStatus.Processing });

        // Act
        var ex = await Assert.ThrowsAsync<InvoiceImportConflictException>(() => _service.CreateAsync(UserId, Request(ClosedInvoice())));

        // Assert
        Assert.Equal(CreditCardInvoiceImportService.ActiveImportMessage, ex.Message);
        await AssertNothingCreatedAsync();
    }

    // --- Confirmação e reimportação ---

    [Fact]
    public async Task ConfirmAsync_OfxBeforeClosing_ShouldCreateItemsOnOpenInvoice()
    {
        // Arrange
        var ofx = Invoice(Tx("DEBIT", "20261105", "-50.00", "b1", "Mercado") + Tx("DEBIT", "20261108", "-20.00", "b2", "Uber"));
        var created = await _service.CreateAsync(UserId, Request(ofx));

        // Act
        var result = await _service.ConfirmAsync(UserId, created.Id, ConfirmAll(_savedJob!));

        // Assert
        Assert.Equal("Confirmed", result.Status);
        Assert.Equal(2, _createdRequests.Count);
        Assert.All(_createdRequests, r =>
        {
            Assert.Equal(CreditCardTransactionService.InvoiceImportSource, r.Source);
            Assert.Equal("2026-12", r.TargetReferenceMonth);
            Assert.NotNull(r.ImportFingerprint);
        });
    }

    [Fact]
    public async Task ConfirmAsync_OfxWithInstallment_ShouldCreateRemainingInstallments()
    {
        // Arrange
        await _service.CreateAsync(UserId, Request(ClosedInvoice()));
        var job = _savedJob!;
        var request = ConfirmAll(job);
        var installment = job.Items.Single(i => i.InstallmentNumber == 9);
        Assert.False(installment.IsSelectedByDefault); // parcelamento anterior não cadastrado: vem desmarcado
        request.Items.Add(new ConfirmInvoiceImportItemRequestDto
        {
            Id = installment.Id, Date = installment.Date, Description = installment.Description,
            Amount = installment.Amount, InstallmentNumber = 9, TotalInstallments = 10
        });

        // Act
        await _service.ConfirmAsync(UserId, job.Id, request);

        // Assert
        var created = _createdRequests.Single(r => r.TotalInstallments == 10);
        Assert.Equal(9, created.FirstInstallmentNumber);
        Assert.Equal(120.50m * 10, created.TotalAmount);
    }

    [Fact]
    public async Task CreateAsync_ReimportingSameOfxAfterConfirmation_ShouldMarkItemsAsAlreadyImported()
    {
        // Arrange — primeira importação confirmada; os lançamentos gravados guardam o fingerprint
        await _service.CreateAsync(UserId, Request(ClosedInvoice()));
        var first = _savedJob!;
        await _service.ConfirmAsync(UserId, first.Id, ConfirmAll(first));
        foreach (var request in _createdRequests)
        {
            _existing.Add(new CreditCardTransaction
            {
                Id = $"existing-{_existing.Count}", UserId = UserId, CreditCardId = CardId,
                Description = request.Description, PurchaseDate = request.PurchaseDate,
                TotalAmount = request.TotalAmount, InstallmentAmount = request.TotalAmount,
                ImportFingerprint = request.ImportFingerprint, Source = request.Source
            });
        }
        first.Status = InvoiceImportStatus.Confirmed;
        _imports.GetLastConfirmedByCardAsync(UserId, CardId, "2026-11").Returns(first);

        // Act — mesmo arquivo com uma compra nova
        var ofx = ClosedInvoice().Replace("</BANKTRANLIST>",
            Tx("DEBIT", "20261103", "-12.00", "a7", "Banca") + "</BANKTRANLIST>");
        await _service.CreateAsync(UserId, Request(ofx));

        // Assert
        var second = _savedJob!;
        Assert.NotSame(first, second);
        var confirmedIds = _createdRequests.Select(r => r.ImportFingerprint).ToHashSet();
        Assert.All(second.Items.Where(i => confirmedIds.Contains(i.Fingerprint)),
            i => Assert.Contains(InvoiceImportWarningCode.AlreadyImported, i.Warnings));
        var newItem = second.Items.Single(i => i.Description == "Banca");
        Assert.DoesNotContain(InvoiceImportWarningCode.AlreadyImported, newItem.Warnings);
        Assert.True(newItem.IsSelectedByDefault);
        Assert.Contains(second.Warnings, w => w.Code == InvoiceImportWarningCode.InvoiceAlreadyImported);
    }
}
