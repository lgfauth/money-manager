using System.Text.Json;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Messages;
using MoneyManager.Application.DTOs.Response;
using MoneyManager.Application.Services;

namespace MoneyManager.Infrastructure.Services.AI;

public class AnthropicReceiptAnalysisService : IReceiptAnalysisService
{
    private const int MaxTokens = 1024;

    private const string AnalysisPrompt = """
        Analyze this receipt, bill, or payment confirmation image and extract the following information. Respond ONLY with a valid JSON object, no markdown, no explanation.

        {
          "description": "merchant name or bill description",
          "amount": 0.00,
          "date": "YYYY-MM-DD",
          "transactionType": "expense or income",
          "categoryHint": "category in Portuguese or null",
          "paymentMethod": "payment method in Portuguese or null",
          "installments": null or number,
          "notes": "any extra relevant info or null",
          "confidence": 0.0 to 1.0
        }

        Rules:
        - amount is always a positive number
        - date format is YYYY-MM-DD; use today if not found
        - transactionType is "expense" for purchases/bills, "income" for deposits/refunds
        - categoryHint suggestions: Alimentação, Transporte, Saúde, Lazer, Contas fixas, Compras, Educação, Serviços
        - confidence reflects how clearly the receipt data was readable
        """;

    private readonly IAnthropicClient _client;
    private readonly AnthropicSettings _settings;

    public AnthropicReceiptAnalysisService(IAnthropicClient client, AnthropicSettings settings)
    {
        _client = client;
        _settings = settings;
    }

    public async Task<ReceiptAnalysisResultDto> AnalyzeAsync(string fileBase64, string mimeType)
    {
        if (!_settings.IsConfigured)
            throw new InvalidOperationException(
                "Serviço de análise indisponível: chave de API não configurada. Defina a variável de ambiente 'Anthropic__ApiKey'.");

        var parameters = new MessageCreateParams
        {
            Model = _settings.Model,
            MaxTokens = MaxTokens,
            // Haiku 5.5 pensa antes de responder por padrão (tokens cobrados); a extração não precisa disso
            Thinking = new ThinkingConfigDisabled(),
            Messages =
            [
                new UserMessageParam
                {
                    Content = new List<ContentBlockParam>
                    {
                        new ImageBlockParam
                        {
                            Source = new Base64ImageSource { Data = fileBase64, MediaType = mimeType }
                        },
                        // O modelo não sabe a data atual; sem ela, "use today" vira uma data inventada
                        new TextBlockParam
                        {
                            Text = $"{AnalysisPrompt}\nToday's date is {DateOnly.FromDateTime(DateTime.UtcNow):yyyy-MM-dd}."
                        }
                    }
                }
            ]
        };

        Message message;
        try
        {
            message = await _client.Messages.Create(parameters);
        }
        catch (AnthropicApiException ex)
        {
            // Só a mensagem curta da Anthropic, sem o corpo bruto da resposta
            throw new InvalidOperationException(
                $"Falha na extração do comprovante. Status: {ex.StatusCode}. Detalhes: {ex.ApiMessage}", ex);
        }
        catch (AnthropicInvalidDataException ex)
        {
            throw new InvalidOperationException("Falha ao processar a resposta do serviço de análise.", ex);
        }
        catch (Exception ex)
        {
            // Rede, tempo esgotado ou falha de E/S antes da resposta
            throw new InvalidOperationException("Serviço de análise indisponível.", ex);
        }

        // A resposta pode começar com blocos "thinking", então o texto é localizado pelo tipo do
        // bloco, não pela posição.
        string extractedText;
        string? stopReason;
        try
        {
            stopReason = message.StopReason?.Raw();
            extractedText = string.Concat(message.Content
                .Select(block => block.Value)
                .OfType<TextBlock>()
                .Select(block => block.Text));
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException("Falha ao processar a resposta do serviço de análise.", ex);
        }

        if (stopReason == "refusal")
            throw new InvalidOperationException("Falha na extração do comprovante: o serviço de análise recusou a imagem.");

        if (stopReason == "max_tokens" && string.IsNullOrWhiteSpace(extractedText))
            throw new InvalidOperationException("Falha na extração do comprovante: resposta do serviço de análise foi interrompida.");

        // Extrair apenas o JSON da resposta (remover possível markdown)
        var jsonStart = extractedText.IndexOf('{');
        var jsonEnd = extractedText.LastIndexOf('}');
        if (jsonStart < 0 || jsonEnd < 0)
            throw new InvalidOperationException("Resposta do serviço não contém dados estruturados.");

        var resultJson = extractedText[jsonStart..(jsonEnd + 1)];

        try
        {
            using var resultDoc = JsonDocument.Parse(resultJson);
            var root = resultDoc.RootElement;

            var todayStr = DateOnly.FromDateTime(DateTime.UtcNow).ToString("yyyy-MM-dd");

            var dateStr = root.TryGetProperty("date", out var dateProp) ? dateProp.GetString() ?? todayStr : todayStr;
            if (!DateOnly.TryParseExact(dateStr, "yyyy-MM-dd", out var date))
                date = DateOnly.FromDateTime(DateTime.UtcNow);

            return new ReceiptAnalysisResultDto(
                Description: root.TryGetProperty("description", out var desc) ? desc.GetString() ?? string.Empty : string.Empty,
                Amount: root.TryGetProperty("amount", out var amount) ? amount.GetDecimal() : 0,
                Date: date,
                TransactionType: root.TryGetProperty("transactionType", out var type) ? type.GetString() ?? "expense" : "expense",
                CategoryHint: root.TryGetProperty("categoryHint", out var cat) && cat.ValueKind != JsonValueKind.Null ? cat.GetString() : null,
                PaymentMethod: root.TryGetProperty("paymentMethod", out var pm) && pm.ValueKind != JsonValueKind.Null ? pm.GetString() : null,
                Installments: root.TryGetProperty("installments", out var inst) && inst.ValueKind != JsonValueKind.Null ? inst.GetInt32() : null,
                Notes: root.TryGetProperty("notes", out var notes) && notes.ValueKind != JsonValueKind.Null ? notes.GetString() : null,
                Confidence: root.TryGetProperty("confidence", out var conf) ? conf.GetDecimal() : 0
            );
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException("Falha ao interpretar os dados extraídos do comprovante.", ex);
        }
    }
}
