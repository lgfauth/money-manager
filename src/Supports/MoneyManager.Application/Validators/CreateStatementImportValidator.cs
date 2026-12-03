using System.Text;
using FluentValidation;
using MoneyManager.Application.DTOs.Request;
using MoneyManager.Domain.Enums;

namespace MoneyManager.Application.Validators;

/// <summary>
/// Regras do upload de extrato de conta, um único tipo por envio: um OFX (até 5 MB), um PDF (até 20 MB),
/// de 1 a 10 imagens JPEG/PNG/WebP (até 10 MB cada e 40 MB no total) ou uma planilha <c>.xlsx</c> (até 5 MB).
/// O OFX é reconhecido pela extensão <c>.ofx</c> ou pelo conteúdo (cabeçalho <c>OFXHEADER</c> ou elemento
/// <c>&lt;OFX&gt;</c>), nunca pelo MIME, que varia entre navegadores. PDF e imagens precisam ter a assinatura do
/// tipo declarado. A leitura completa do OFX e as regras de conteúdo da planilha ficam nos leitores.
/// </summary>
public class CreateStatementImportValidator : AbstractValidator<CreateStatementImportRequestDto>
{
    public const long MaxOfxBytes = 5L * 1024 * 1024;
    public const long MaxPdfBytes = 20L * 1024 * 1024;
    public const int MaxImages = 10;
    public const long MaxImageBytes = 10L * 1024 * 1024;
    public const long MaxTotalImageBytes = 40L * 1024 * 1024;
    public const long MaxSpreadsheetBytes = 5L * 1024 * 1024;

    /// <summary>Limite do corpo da requisição multipart (maior lote permitido + margem do multipart).</summary>
    public const long MaxRequestBytes = 42L * 1024 * 1024;

    public const string PdfContentType = "application/pdf";
    public const string XlsxContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    private const string GenericContentType = "application/octet-stream";

    public static readonly IReadOnlySet<string> ImageContentTypes =
        new HashSet<string>(StringComparer.Ordinal) { "image/jpeg", "image/png", "image/webp" };

    // Quantos bytes iniciais são inspecionados para reconhecer o OFX pelo conteúdo
    private const int SniffBytes = 4096;

    public const string UnsupportedTypeMessage =
        "Formato de arquivo não aceito. Envie o extrato em OFX (o formato mais preciso), PDF, imagens JPEG, PNG ou WebP, " +
        "ou planilha .xlsx. Arquivos .xls, .xlsm, .csv e .qif não são aceitos: exporte o extrato em um desses formatos " +
        "pelo site ou aplicativo do banco.";
    public const string ExportAsXlsxMessage =
        "Envie a planilha no formato .xlsx, sem senha: abra o arquivo no Excel e salve como .xlsx, ou exporte o extrato em OFX ou PDF.";
    public const string MixedTypesMessage =
        "Envie um único OFX, um único PDF, uma única planilha ou só imagens, sem misturar os tipos de arquivo.";

    public CreateStatementImportValidator()
    {
        RuleFor(x => x.AccountId)
            .NotEmpty().WithMessage("Informe a conta do extrato.")
            .Matches("^[0-9a-fA-F]{24}$").WithMessage("Conta inválida.");

        RuleFor(x => x.Files)
            .Must(f => f is { Count: > 0 }).WithMessage("Envie o extrato da conta em OFX, PDF, imagens ou planilha .xlsx.");

        RuleForEach(x => x.Files)
            .Must(f => f.SizeBytes > 0).WithMessage("O arquivo enviado está vazio.")
            .Must(f => f.SizeBytes == 0 || ResolveSourceType(f) is not null).WithMessage(UnsupportedTypeMessage);

        When(x => x.Files is { Count: > 0 } && x.Files.All(f => f.SizeBytes > 0 && ResolveSourceType(f) is not null), () =>
        {
            RuleFor(x => x.Files)
                .Must(f => f.Select(ResolveSourceType).Distinct().Count() == 1)
                .WithMessage(MixedTypesMessage);

            When(x => IsSingleType(x.Files, StatementImportSourceType.Ofx), () =>
            {
                RuleFor(x => x.Files)
                    .Must(f => f.Count == 1).WithMessage("Envie apenas um arquivo OFX por importação.")
                    .Must(f => f.All(file => file.SizeBytes <= MaxOfxBytes))
                    .WithMessage("O arquivo OFX excede o tamanho máximo de 5 MB.");
            });

            When(x => IsSingleType(x.Files, StatementImportSourceType.Pdf), () =>
            {
                RuleFor(x => x.Files)
                    .Must(f => f.Count == 1).WithMessage("Envie apenas um PDF por importação.")
                    .Must(f => f.All(file => file.SizeBytes <= MaxPdfBytes))
                    .WithMessage("O PDF excede o tamanho máximo de 20 MB.")
                    .Must(f => f.All(HasExpectedSignature))
                    .WithMessage("O arquivo enviado não é um PDF válido.");
            });

            When(x => IsSingleType(x.Files, StatementImportSourceType.Images), () =>
            {
                RuleFor(x => x.Files)
                    .Must(f => f.Count <= MaxImages).WithMessage("Envie no máximo 10 imagens por importação.")
                    .Must(f => f.All(file => file.SizeBytes <= MaxImageBytes))
                    .WithMessage("Cada imagem pode ter no máximo 10 MB.")
                    .Must(f => f.Sum(file => file.SizeBytes) <= MaxTotalImageBytes)
                    .WithMessage("As imagens somam mais de 40 MB.")
                    .Must(f => f.All(HasExpectedSignature))
                    .WithMessage("Uma das imagens está corrompida ou não corresponde ao tipo informado.");
            });

            When(x => IsSingleType(x.Files, StatementImportSourceType.Spreadsheet), () =>
            {
                RuleFor(x => x.Files)
                    .Must(f => f.Count == 1).WithMessage("Envie apenas uma planilha por importação.")
                    .Must(f => f.All(file => file.SizeBytes <= MaxSpreadsheetBytes))
                    .WithMessage("A planilha excede o tamanho máximo de 5 MB.")
                    // .xls antigo e .xlsx com senha são arquivos OLE, não ZIP
                    .Must(f => f.All(file => !StartsWith(file.Content, 0, [0xD0, 0xCF, 0x11, 0xE0])))
                    .WithMessage(ExportAsXlsxMessage)
                    .Must(f => f.All(file => StartsWith(file.Content, 0, [0xD0, 0xCF, 0x11, 0xE0]) || StartsWith(file.Content, 0, [0x50, 0x4B, 0x03, 0x04])))
                    .WithMessage("O arquivo enviado não é uma planilha .xlsx válida. Exporte o extrato novamente em .xlsx.");
            });
        });
    }

    /// <summary>Normaliza o content type (minúsculas, sem parâmetros como charset).</summary>
    public static string NormalizeContentType(string? contentType) =>
        (contentType ?? string.Empty).Split(';')[0].Trim().ToLowerInvariant();

    /// <summary>
    /// Tipo de origem do arquivo, ou null se não for aceito. OFX pela extensão ou pelo conteúdo; PDF e imagens
    /// pelo content type; planilha pelo content type do <c>.xlsx</c> ou, para <c>application/octet-stream</c> e o
    /// tipo do Excel antigo (enviados por alguns navegadores e celulares), pela extensão <c>.xlsx</c>.
    /// </summary>
    public static StatementImportSourceType? ResolveSourceType(StatementImportUploadFileRequestDto file)
    {
        if (file.FileName.EndsWith(".ofx", StringComparison.OrdinalIgnoreCase))
            return StatementImportSourceType.Ofx;

        var contentType = NormalizeContentType(file.ContentType);
        if (contentType == PdfContentType)
            return StatementImportSourceType.Pdf;
        if (ImageContentTypes.Contains(contentType))
            return StatementImportSourceType.Images;
        if (contentType == XlsxContentType)
            return StatementImportSourceType.Spreadsheet;
        if (file.FileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase)
            && contentType is GenericContentType or "application/vnd.ms-excel")
            return StatementImportSourceType.Spreadsheet;

        // Alguns bancos e celulares baixam o OFX como .txt ou sem extensão
        return LooksLikeOfx(file.Content) ? StatementImportSourceType.Ofx : null;
    }

    /// <summary>Arquivo OFX pela extensão ou pelo conteúdo (OFX 1.x em SGML ou 2.x em XML).</summary>
    public static bool IsOfx(StatementImportUploadFileRequestDto file) =>
        ResolveSourceType(file) == StatementImportSourceType.Ofx;

    private static bool IsSingleType(List<StatementImportUploadFileRequestDto> files, StatementImportSourceType type) =>
        files is { Count: > 0 } && files.All(f => ResolveSourceType(f) == type);

    private static bool LooksLikeOfx(byte[] content)
    {
        if (content.Length == 0)
            return false;

        // Latin-1 mapeia cada byte em um caractere: basta para achar marcadores ASCII em qualquer codificação usual
        var head = Encoding.Latin1.GetString(content, 0, Math.Min(content.Length, SniffBytes));
        return head.Contains("OFXHEADER", StringComparison.OrdinalIgnoreCase)
               || head.Contains("<OFX>", StringComparison.OrdinalIgnoreCase);
    }

    // Confere os bytes iniciais do arquivo com o tipo declarado (evita enviar à IA um arquivo com tipo falso)
    private static bool HasExpectedSignature(StatementImportUploadFileRequestDto file)
    {
        var c = file.Content;
        return NormalizeContentType(file.ContentType) switch
        {
            PdfContentType => StartsWith(c, 0, "%PDF-"u8),
            "image/jpeg" => StartsWith(c, 0, [0xFF, 0xD8, 0xFF]),
            "image/png" => StartsWith(c, 0, [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]),
            "image/webp" => StartsWith(c, 0, "RIFF"u8) && StartsWith(c, 8, "WEBP"u8),
            _ => false
        };
    }

    private static bool StartsWith(byte[] content, int offset, ReadOnlySpan<byte> signature) =>
        content.Length >= offset + signature.Length
        && content.AsSpan(offset, signature.Length).SequenceEqual(signature);
}
