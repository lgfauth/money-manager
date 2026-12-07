using System.Text.Json.Serialization;
using MoneyManager.Domain.Enums;

namespace MoneyManager.Application.DTOs.Request;

/// <summary>
/// Assunto e corpo (Markdown) de um template editado no Backoffice; usado para salvar e para
/// pré-visualizar.
/// </summary>
public class EmailTemplateUpdateRequestDto
{
    /// <summary>Tipo do template, definido pela rota (não vem do corpo da requisição).</summary>
    [JsonIgnore]
    public EmailType Type { get; set; }

    public string Subject { get; set; } = string.Empty;

    public string Markdown { get; set; } = string.Empty;
}

/// <summary>Endereço que recebe o envio de teste de um template.</summary>
public class EmailTemplateSendTestRequestDto
{
    public string ToEmail { get; set; } = string.Empty;
}
