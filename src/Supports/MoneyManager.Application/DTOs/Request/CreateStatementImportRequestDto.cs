namespace MoneyManager.Application.DTOs.Request;

/// <summary>
/// Upload de um extrato de conta para importação. O controller converte o multipart neste DTO,
/// que não depende do ASP.NET.
/// </summary>
public class CreateStatementImportRequestDto
{
    public string AccountId { get; set; } = string.Empty;
    public List<StatementImportUploadFileRequestDto> Files { get; set; } = [];
}

public class StatementImportUploadFileRequestDto
{
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public byte[] Content { get; set; } = [];

    public long SizeBytes => Content.LongLength;
}
