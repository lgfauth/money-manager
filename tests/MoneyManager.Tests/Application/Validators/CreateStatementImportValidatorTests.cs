using System.Text;
using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.Validators;
using Xunit;

namespace MoneyManager.Tests.Application.Validators;

public class CreateStatementImportValidatorTests
{
    private const string AccountId = "64b7f0c2a1b2c3d4e5f60718";

    private readonly CreateStatementImportValidator _validator = new();

    internal static StatementImportUploadFileRequestDto Ofx(string fileName = "extrato.ofx", string contentType = "application/x-ofx") => new()
    {
        FileName = fileName,
        ContentType = contentType,
        Content = Encoding.ASCII.GetBytes("OFXHEADER:100\nDATA:OFXSGML\nVERSION:102\n\n<OFX><BANKMSGSRSV1></BANKMSGSRSV1></OFX>")
    };

    private static StatementImportUploadFileRequestDto File(string fileName, string contentType, byte[] content) =>
        new() { FileName = fileName, ContentType = contentType, Content = content };

    private static CreateStatementImportRequestDto Request(params StatementImportUploadFileRequestDto[] files) =>
        new() { AccountId = AccountId, Files = [.. files] };

    private async Task<string[]> ErrorsOf(CreateStatementImportRequestDto request)
    {
        var result = await _validator.ValidateAsync(request);
        return result.Errors.Select(e => e.ErrorMessage).ToArray();
    }

    [Fact]
    public async Task Validate_WithSingleOfx_ShouldPass()
    {
        // Act & Assert
        Assert.Empty(await ErrorsOf(Request(Ofx())));
    }

    [Theory]
    [InlineData("extrato.OFX", "application/octet-stream")]
    [InlineData("extrato.ofx", "text/plain")]
    [InlineData("extrato.ofx", "")]
    public async Task Validate_WithOfxExtension_ShouldPassWhateverTheContentType(string fileName, string contentType)
    {
        // Act & Assert
        Assert.Empty(await ErrorsOf(Request(Ofx(fileName, contentType))));
    }

    [Theory]
    [InlineData("OFXHEADER:100\nDATA:OFXSGML\n\n<OFX></OFX>")]
    [InlineData("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<?OFX OFXHEADER=\"200\" VERSION=\"220\"?>\n<OFX></OFX>")]
    [InlineData("<?xml version=\"1.0\"?>\n<ofx></ofx>")]
    public async Task Validate_WithOfxContentAndOtherExtension_ShouldPass(string content)
    {
        // Arrange: alguns bancos e celulares baixam o OFX como .txt ou sem extensão
        var file = File("extrato.txt", "text/plain", Encoding.UTF8.GetBytes(content));

        // Act & Assert
        Assert.Empty(await ErrorsOf(Request(file)));
    }

    [Theory]
    [InlineData("extrato.csv", "text/csv", "data;descricao;valor")]
    [InlineData("extrato.qif", "application/qif", "!Type:Bank")]
    [InlineData("extrato.xls", "application/vnd.ms-excel", "\u00d0\u00cf\u0011\u00e0")]
    [InlineData("extrato.xlsm", "application/vnd.ms-excel.sheet.macroenabled.12", "PK\u0003\u0004")]
    [InlineData("extrato.ods", "application/vnd.oasis.opendocument.spreadsheet", "PK\u0003\u0004")]
    [InlineData("extrato.txt", "text/plain", "data;descricao;valor")]
    public async Task Validate_WithUnsupportedFormat_ShouldFailWithExportGuidance(string fileName, string contentType, string content)
    {
        // Arrange
        var file = File(fileName, contentType, Encoding.Latin1.GetBytes(content));

        // Act
        var errors = await ErrorsOf(Request(file));

        // Assert
        Assert.Equal(new[] { CreateStatementImportValidator.UnsupportedTypeMessage }, errors);
    }

    // --- PDF, imagens e planilha ---

    private static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF-1.7 extrato");
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0x00];
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00];
    private static readonly byte[] Webp = Encoding.ASCII.GetBytes("RIFF\0\0\0\0WEBPVP8 ");
    private static readonly byte[] Xlsx = [0x50, 0x4B, 0x03, 0x04, 0x00];
    private const string XlsxType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    private static byte[] Sized(byte[] signature, long size)
    {
        var content = new byte[size];
        signature.CopyTo(content, 0);
        return content;
    }

    [Fact]
    public async Task Validate_WithSinglePdf_ShouldPass()
    {
        // Act & Assert
        Assert.Empty(await ErrorsOf(Request(File("extrato.pdf", "application/pdf", Pdf))));
    }

    [Fact]
    public async Task Validate_WithTenImagesOfAllAcceptedTypes_ShouldPass()
    {
        // Arrange
        var images = Enumerable.Range(0, 10)
            .Select(i => (i % 3) switch
            {
                0 => File($"p{i}.jpg", "image/jpeg", Jpeg),
                1 => File($"p{i}.png", "image/png", Png),
                _ => File($"p{i}.webp", "image/webp", Webp)
            })
            .ToArray();

        // Act & Assert
        Assert.Empty(await ErrorsOf(Request(images)));
    }

    [Theory]
    [InlineData("extrato.xlsx", XlsxType)]
    [InlineData("extrato.xlsx", "application/octet-stream")]
    [InlineData("extrato.XLSX", "application/vnd.ms-excel")]
    public async Task Validate_WithSingleXlsx_ShouldPass(string fileName, string contentType)
    {
        // Act & Assert
        Assert.Empty(await ErrorsOf(Request(File(fileName, contentType, Xlsx))));
    }

    [Fact]
    public async Task Validate_WithMixedTypes_ShouldFail()
    {
        // Act
        var errors = await ErrorsOf(Request(File("extrato.pdf", "application/pdf", Pdf), File("p.jpg", "image/jpeg", Jpeg)));

        // Assert
        Assert.Equal(new[] { CreateStatementImportValidator.MixedTypesMessage }, errors);
    }

    [Fact]
    public async Task Validate_WithOfxAndPdf_ShouldFailAsMixed()
    {
        // Act
        var errors = await ErrorsOf(Request(Ofx(), File("extrato.pdf", "application/pdf", Pdf)));

        // Assert
        Assert.Equal(new[] { CreateStatementImportValidator.MixedTypesMessage }, errors);
    }

    [Fact]
    public async Task Validate_WithTwoPdfs_ShouldFail()
    {
        // Act
        var errors = await ErrorsOf(Request(File("a.pdf", "application/pdf", Pdf), File("b.pdf", "application/pdf", Pdf)));

        // Assert
        Assert.Contains("Envie apenas um PDF por importação.", errors);
    }

    [Fact]
    public async Task Validate_WithPdfOver20Mb_ShouldFail()
    {
        // Act
        var errors = await ErrorsOf(Request(File("extrato.pdf", "application/pdf",
            Sized(Pdf, CreateStatementImportValidator.MaxPdfBytes + 1))));

        // Assert
        Assert.Equal(new[] { "O PDF excede o tamanho máximo de 20 MB." }, errors);
    }

    [Fact]
    public async Task Validate_WithPdfWithoutSignature_ShouldFail()
    {
        // Act
        var errors = await ErrorsOf(Request(File("extrato.pdf", "application/pdf", Encoding.ASCII.GetBytes("nao e pdf"))));

        // Assert
        Assert.Equal(new[] { "O arquivo enviado não é um PDF válido." }, errors);
    }

    [Fact]
    public async Task Validate_WithElevenImages_ShouldFail()
    {
        // Act
        var errors = await ErrorsOf(Request(Enumerable.Range(0, 11).Select(i => File($"p{i}.jpg", "image/jpeg", Jpeg)).ToArray()));

        // Assert
        Assert.Equal(new[] { "Envie no máximo 10 imagens por importação." }, errors);
    }

    [Fact]
    public async Task Validate_WithImageOver10Mb_ShouldFail()
    {
        // Act
        var errors = await ErrorsOf(Request(File("p.jpg", "image/jpeg", Sized(Jpeg, CreateStatementImportValidator.MaxImageBytes + 1))));

        // Assert
        Assert.Equal(new[] { "Cada imagem pode ter no máximo 10 MB." }, errors);
    }

    [Fact]
    public async Task Validate_WithImagesOver40MbInTotal_ShouldFail()
    {
        // Arrange — 5 imagens de 9 MB: cada uma dentro do limite, o total acima
        var images = Enumerable.Range(0, 5)
            .Select(i => File($"p{i}.jpg", "image/jpeg", Sized(Jpeg, 9L * 1024 * 1024)))
            .ToArray();

        // Act
        var errors = await ErrorsOf(Request(images));

        // Assert
        Assert.Equal(new[] { "As imagens somam mais de 40 MB." }, errors);
    }

    [Fact]
    public async Task Validate_WithImageWhoseContentDoesNotMatchType_ShouldFail()
    {
        // Act
        var errors = await ErrorsOf(Request(File("p.png", "image/png", Jpeg)));

        // Assert
        Assert.Equal(new[] { "Uma das imagens está corrompida ou não corresponde ao tipo informado." }, errors);
    }

    [Fact]
    public async Task Validate_WithXlsxOver5Mb_ShouldFail()
    {
        // Act
        var errors = await ErrorsOf(Request(File("extrato.xlsx", XlsxType, Sized(Xlsx, CreateStatementImportValidator.MaxSpreadsheetBytes + 1))));

        // Assert
        Assert.Equal(new[] { "A planilha excede o tamanho máximo de 5 MB." }, errors);
    }

    [Fact]
    public async Task Validate_WithPasswordProtectedXlsx_ShouldFailWithExportGuidance()
    {
        // Arrange — .xlsx com senha é um arquivo OLE, não ZIP
        var file = File("extrato.xlsx", XlsxType, [0xD0, 0xCF, 0x11, 0xE0, 0xA1]);

        // Act
        var errors = await ErrorsOf(Request(file));

        // Assert
        Assert.Equal(new[] { CreateStatementImportValidator.ExportAsXlsxMessage }, errors);
    }

    [Fact]
    public async Task Validate_WithTwoSpreadsheets_ShouldFail()
    {
        // Act
        var errors = await ErrorsOf(Request(File("a.xlsx", XlsxType, Xlsx), File("b.xlsx", XlsxType, Xlsx)));

        // Assert
        Assert.Contains("Envie apenas uma planilha por importação.", errors);
    }

    [Fact]
    public async Task Validate_WithTwoOfxFiles_ShouldFail()
    {
        // Act
        var errors = await ErrorsOf(Request(Ofx(), Ofx("outro.ofx")));

        // Assert
        Assert.Contains("Envie apenas um arquivo OFX por importação.", errors);
    }

    [Fact]
    public async Task Validate_WithoutFiles_ShouldFail()
    {
        // Act
        var errors = await ErrorsOf(Request());

        // Assert
        Assert.Contains("Envie o extrato da conta em OFX, PDF, imagens ou planilha .xlsx.", errors);
    }

    [Fact]
    public async Task Validate_WithEmptyFile_ShouldFailOnlyAsEmpty()
    {
        // Act
        var errors = await ErrorsOf(Request(File("extrato.ofx", "application/x-ofx", [])));

        // Assert
        Assert.Equal(new[] { "O arquivo enviado está vazio." }, errors);
    }

    [Fact]
    public async Task Validate_WithOfxOver5Mb_ShouldFail()
    {
        // Arrange
        var content = new byte[CreateStatementImportValidator.MaxOfxBytes + 1];
        Encoding.ASCII.GetBytes("OFXHEADER:100").CopyTo(content, 0);

        // Act
        var errors = await ErrorsOf(Request(File("extrato.ofx", "application/x-ofx", content)));

        // Assert
        Assert.Equal(new[] { "O arquivo OFX excede o tamanho máximo de 5 MB." }, errors);
    }

    [Fact]
    public async Task Validate_WithOfxOfExactly5Mb_ShouldPass()
    {
        // Arrange
        var content = new byte[CreateStatementImportValidator.MaxOfxBytes];
        Encoding.ASCII.GetBytes("OFXHEADER:100").CopyTo(content, 0);

        // Act & Assert
        Assert.Empty(await ErrorsOf(Request(File("extrato.ofx", "application/x-ofx", content))));
    }

    [Theory]
    [InlineData("", "Informe a conta do extrato.")]
    [InlineData("conta-1", "Conta inválida.")]
    public async Task Validate_WithMissingOrInvalidAccount_ShouldFail(string accountId, string expected)
    {
        // Arrange
        var request = new CreateStatementImportRequestDto { AccountId = accountId, Files = [Ofx()] };

        // Act
        var errors = await ErrorsOf(request);

        // Assert
        Assert.Contains(expected, errors);
    }
}
