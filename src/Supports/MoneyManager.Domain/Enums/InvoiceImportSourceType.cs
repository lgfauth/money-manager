using System.Text.Json.Serialization;

namespace MoneyManager.Domain.Enums;

/// <summary>
/// Tipo de origem dos arquivos de uma importação de fatura (um único tipo por upload). PDF, imagens e planilha
/// são lidos pela IA no Worker; o OFX é lido na própria API, sem IA e sem gravar o arquivo.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum InvoiceImportSourceType
{
    Pdf,
    Images,
    Spreadsheet,
    Ofx
}
