using System.Text.Json.Serialization;
using MoneyManager.Domain.Enums;

namespace MoneyManager.Application.DTOs.Response;

/// <summary>Template de e-mail na lista do Backoffice.</summary>
public class EmailTemplateSummaryResponseDto
{
    public EmailType Type { get; set; }

    /// <summary>Nome do tipo para a interface (ex.: "Confirmação de e-mail").</summary>
    public string DisplayName { get; set; } = string.Empty;

    public string Subject { get; set; } = string.Empty;

    /// <summary>Verdadeiro enquanto o template for o padrão do sistema (nunca editado).</summary>
    public bool IsDefault { get; set; }

    /// <summary>Operador da última alteração, ou <c>system</c> no padrão; nulo se ainda não foi gravado.</summary>
    public string? UpdatedBy { get; set; }

    public DateTime? UpdatedAt { get; set; }

    /// <summary>Placeholders que podem ser usados no assunto e no corpo, sem as chaves.</summary>
    public List<string> AllowedPlaceholders { get; set; } = [];

    /// <summary>Placeholders que precisam aparecer no corpo, sem as chaves.</summary>
    public List<string> RequiredPlaceholders { get; set; } = [];
}

/// <summary>Template de e-mail para edição: os dados da lista mais o corpo em Markdown.</summary>
public class EmailTemplateResponseDto : EmailTemplateSummaryResponseDto
{
    [JsonPropertyOrder(1)]
    public string Markdown { get; set; } = string.Empty;
}

/// <summary>E-mail montado com os dados de exemplo: assunto, HTML completo (com cabeçalho e rodapé) e texto.</summary>
public class EmailTemplatePreviewResponseDto
{
    public string Subject { get; set; } = string.Empty;
    public string Html { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
}

/// <summary>Envio de teste gravado na fila.</summary>
public class EmailTemplateSendTestResponseDto
{
    public string OutboxItemId { get; set; } = string.Empty;
}
