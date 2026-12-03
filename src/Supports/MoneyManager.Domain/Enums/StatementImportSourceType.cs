using System.Text.Json.Serialization;

namespace MoneyManager.Domain.Enums;

/// <summary>
/// Tipo de origem de uma importação de extrato (um único tipo por upload).
/// OFX é lido diretamente na API; os demais são lidos pela IA no Worker.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum StatementImportSourceType
{
    Ofx,
    Pdf,
    Images,
    Spreadsheet
}
