using Microsoft.Extensions.Logging;
using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.DTOs.Response;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Interfaces;

namespace MoneyManager.Application.Services.Assistant;

public interface IAssistantAdminService
{
    /// <summary>Configurações atuais (ou os padrões, se o documento não existir) e os modelos aceitos.</summary>
    Task<AssistantSettingsResponseDto> GetSettingsAsync();

    /// <summary>
    /// Grava as configurações já validadas por <c>AssistantSettingsUpdateValidator</c>. Valem na
    /// pergunta seguinte, porque a API Operacional lê o documento a cada pergunta.
    /// </summary>
    Task<AssistantAdminChange<AssistantSettingsResponseDto>> UpdateSettingsAsync(
        AssistantSettingsUpdateRequestDto request, string operatorUsername);

    /// <summary>Todas as versões do prompt, da mais recente para a mais antiga.</summary>
    Task<IReadOnlyList<AssistantPromptResponseDto>> GetPromptsAsync();

    /// <summary>Cria a próxima versão do prompt, desativada.</summary>
    Task<AssistantPromptResponseDto> CreatePromptAsync(AssistantPromptCreateRequestDto request, string operatorUsername);

    /// <summary>
    /// Ativa a versão e desativa a anterior; as perguntas seguintes gravam essa versão. Versão
    /// inexistente lança <see cref="KeyNotFoundException"/>. Devolve as versões ativas antes e depois.
    /// </summary>
    Task<AssistantAdminChange<int?>> ActivatePromptAsync(int version, string operatorUsername);
}

/// <summary>
/// Regras das telas de Configurações e de prompts do assistente no Backoffice (especificação 009).
/// Fica na Application para ser testada sem a API do Backoffice, que registra a auditoria.
/// </summary>
public class AssistantAdminService : IAssistantAdminService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly AssistantOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<AssistantAdminService> _logger;

    public AssistantAdminService(
        IUnitOfWork unitOfWork,
        AssistantOptions options,
        TimeProvider timeProvider,
        ILogger<AssistantAdminService> logger)
    {
        _unitOfWork = unitOfWork;
        _options = options;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<AssistantSettingsResponseDto> GetSettingsAsync()
    {
        var settings = await _unitOfWork.AssistantSettings.GetAsync() ?? new AssistantSettings();
        return MapSettings(settings);
    }

    public async Task<AssistantAdminChange<AssistantSettingsResponseDto>> UpdateSettingsAsync(
        AssistantSettingsUpdateRequestDto request, string operatorUsername)
    {
        ArgumentNullException.ThrowIfNull(request);

        var current = await _unitOfWork.AssistantSettings.GetAsync();
        var previous = current is null ? null : MapSettings(current);

        var settings = current ?? new AssistantSettings();
        settings.Enabled = request.Enabled;
        settings.Model = CanonicalModel(request.Model);
        settings.DailyQuota = request.DailyQuota;
        settings.MonthlyCostCapUsd = request.MonthlyCostCapUsd;
        settings.ErrorAlertThresholdPercent = request.ErrorAlertThresholdPercent;
        settings.UpdatedBy = NormalizeOperator(operatorUsername);
        settings.UpdatedAt = _timeProvider.GetUtcNow().UtcDateTime;

        await _unitOfWork.AssistantSettings.SaveAsync(settings);

        _logger.LogInformation(
            "Configurações do assistente alteradas por {Operator}: ligado {Enabled}, modelo {Model}, cota {DailyQuota}, " +
            "teto {MonthlyCostCapUsd}, limiar {ErrorAlertThresholdPercent}",
            settings.UpdatedBy, settings.Enabled, settings.Model, settings.DailyQuota,
            settings.MonthlyCostCapUsd, settings.ErrorAlertThresholdPercent);

        return new AssistantAdminChange<AssistantSettingsResponseDto>(previous, MapSettings(settings));
    }

    public async Task<IReadOnlyList<AssistantPromptResponseDto>> GetPromptsAsync()
    {
        var prompts = await _unitOfWork.AssistantPrompts.GetAllVersionsAsync();
        return prompts.Select(MapPrompt).ToList();
    }

    public async Task<AssistantPromptResponseDto> CreatePromptAsync(AssistantPromptCreateRequestDto request, string operatorUsername)
    {
        ArgumentNullException.ThrowIfNull(request);

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var prompt = await _unitOfWork.AssistantPrompts.AddNextVersionAsync(new AssistantPrompt
        {
            Content = request.Content.Trim(),
            Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(),
            IsActive = false,
            CreatedBy = NormalizeOperator(operatorUsername),
            CreatedAt = now,
            UpdatedAt = now
        });

        _logger.LogInformation("Versão {Version} do prompt do assistente criada por {Operator}", prompt.Version, prompt.CreatedBy);
        return MapPrompt(prompt);
    }

    public async Task<AssistantAdminChange<int?>> ActivatePromptAsync(int version, string operatorUsername)
    {
        var target = await _unitOfWork.AssistantPrompts.GetByVersionAsync(version)
            ?? throw new KeyNotFoundException($"Versão {version} do prompt não encontrada.");

        var previous = await _unitOfWork.AssistantPrompts.GetActiveAsync();

        // Ativar de novo a versão ativa não muda nada; o repositório ainda garante uma só ativa
        await _unitOfWork.AssistantPrompts.ActivateAsync(target.Version, _timeProvider.GetUtcNow().UtcDateTime);

        _logger.LogInformation(
            "Prompt do assistente ativado por {Operator}: versão {PreviousVersion} → {Version}",
            NormalizeOperator(operatorUsername), previous?.Version, target.Version);

        return new AssistantAdminChange<int?>(previous?.Version, target.Version);
    }

    private AssistantSettingsResponseDto MapSettings(AssistantSettings settings) => new()
    {
        Enabled = settings.Enabled,
        Model = settings.Model,
        DailyQuota = settings.DailyQuota,
        MonthlyCostCapUsd = settings.MonthlyCostCapUsd,
        ErrorAlertThresholdPercent = settings.ErrorAlertThresholdPercent,
        UpdatedBy = settings.UpdatedBy,
        UpdatedAt = settings.UpdatedAt,
        AvailableModels = _options.Pricing.Keys.Order(StringComparer.Ordinal).ToList()
    };

    private static AssistantPromptResponseDto MapPrompt(AssistantPrompt prompt) => new()
    {
        Id = prompt.Id,
        Version = prompt.Version,
        Content = prompt.Content,
        IsActive = prompt.IsActive,
        Notes = prompt.Notes,
        CreatedBy = prompt.CreatedBy,
        CreatedAt = prompt.CreatedAt,
        UpdatedAt = prompt.UpdatedAt
    };

    /// <summary>Grava o modelo com a grafia da tabela de preços, que é o identificador aceito pela API.</summary>
    private string CanonicalModel(string model)
    {
        var trimmed = model.Trim();
        return _options.Pricing.Keys.FirstOrDefault(key => string.Equals(key, trimmed, StringComparison.OrdinalIgnoreCase)) ?? trimmed;
    }

    private static string NormalizeOperator(string? operatorUsername)
        => string.IsNullOrWhiteSpace(operatorUsername) ? "unknown" : operatorUsername.Trim();
}
