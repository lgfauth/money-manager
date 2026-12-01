using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.Services.Assistant;
using MoneyManager.Application.Validators;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Interfaces;
using NSubstitute;
using Xunit;

namespace MoneyManager.Tests.Application.Services.Assistant;

public class AssistantAdminServiceTests
{
    private const string Haiku = "claude-haiku-5-5";
    private const string Sonnet = "claude-sonnet-5-5";
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 15, 0, 0, TimeSpan.Zero);

    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly IAssistantSettingsRepository _settings = Substitute.For<IAssistantSettingsRepository>();
    private readonly InMemoryPromptRepository _prompts = new();

    private readonly AssistantOptions _options = new()
    {
        Pricing =
        {
            [Sonnet] = new AssistantModelPricing { InputPerMillionTokens = 2m },
            [Haiku] = new AssistantModelPricing { InputPerMillionTokens = 0.1m }
        }
    };

    public AssistantAdminServiceTests()
    {
        _unitOfWork.AssistantSettings.Returns(_settings);
        _unitOfWork.AssistantPrompts.Returns(_prompts);
    }

    private AssistantAdminService CreateService() => new(
        _unitOfWork, _options, new FixedTimeProvider(Now), NullLogger<AssistantAdminService>.Instance);

    private static AssistantSettingsUpdateRequestDto ValidRequest(string model = Sonnet) => new()
    {
        Enabled = true,
        Model = model,
        DailyQuota = 8,
        MonthlyCostCapUsd = 25.5m,
        ErrorAlertThresholdPercent = 15
    };

    // --- Configurações ---

    [Fact]
    public async Task GetSettingsAsync_ShouldReturnCurrentValuesAndModelsFromPricing()
    {
        // Arrange
        _settings.GetAsync().Returns(new AssistantSettings
        {
            Enabled = false, Model = Haiku, DailyQuota = 5, MonthlyCostCapUsd = 10m, ErrorAlertThresholdPercent = 10, UpdatedBy = "system"
        });

        // Act
        var result = await CreateService().GetSettingsAsync();

        // Assert
        Assert.False(result.Enabled);
        Assert.Equal(Haiku, result.Model);
        Assert.Equal(5, result.DailyQuota);
        Assert.Equal(10m, result.MonthlyCostCapUsd);
        Assert.Equal("system", result.UpdatedBy);
        Assert.Equal([Haiku, Sonnet], result.AvailableModels);
    }

    [Fact]
    public async Task GetSettingsAsync_WithoutDocument_ShouldReturnDisabledDefaults()
    {
        // Arrange
        _settings.GetAsync().Returns((AssistantSettings?)null);

        // Act
        var result = await CreateService().GetSettingsAsync();

        // Assert
        Assert.False(result.Enabled);
        Assert.Equal(5, result.DailyQuota);
    }

    [Fact]
    public async Task UpdateSettingsAsync_ShouldSaveAllFieldsAndReturnPreviousAndCurrent()
    {
        // Arrange
        var stored = new AssistantSettings { Enabled = false, Model = Haiku, DailyQuota = 5, MonthlyCostCapUsd = 10m, ErrorAlertThresholdPercent = 10 };
        _settings.GetAsync().Returns(stored);

        // Act
        var change = await CreateService().UpdateSettingsAsync(ValidRequest(), " operador ");

        // Assert: gravado no documento único, valendo na pergunta seguinte
        await _settings.Received(1).SaveAsync(Arg.Is<AssistantSettings>(s =>
            s.Enabled && s.Model == Sonnet && s.DailyQuota == 8 && s.MonthlyCostCapUsd == 25.5m
            && s.ErrorAlertThresholdPercent == 15 && s.UpdatedBy == "operador" && s.UpdatedAt == Now.UtcDateTime));
        Assert.NotNull(change.Previous);
        Assert.False(change.Previous!.Enabled);
        Assert.Equal(Haiku, change.Previous.Model);
        Assert.Equal(10m, change.Previous.MonthlyCostCapUsd);
        Assert.True(change.Current.Enabled);
        Assert.Equal(Sonnet, change.Current.Model);
        Assert.Equal(8, change.Current.DailyQuota);
    }

    [Fact]
    public async Task UpdateSettingsAsync_ShouldStoreModelWithPricingSpelling()
    {
        // Arrange
        _settings.GetAsync().Returns(new AssistantSettings { Model = Haiku });

        // Act
        var change = await CreateService().UpdateSettingsAsync(ValidRequest(" CLAUDE-SONNET-5-5 "), "admin");

        // Assert
        Assert.Equal(Sonnet, change.Current.Model);
    }

    [Fact]
    public async Task UpdateSettingsAsync_WithoutDocument_ShouldCreateItWithoutPrevious()
    {
        // Arrange
        _settings.GetAsync().Returns((AssistantSettings?)null);

        // Act
        var change = await CreateService().UpdateSettingsAsync(ValidRequest(), "admin");

        // Assert
        Assert.Null(change.Previous);
        await _settings.Received(1).SaveAsync(Arg.Is<AssistantSettings>(s => s.Id == AssistantSettings.SingletonId && s.Enabled));
    }

    // --- Prompts ---

    [Fact]
    public async Task CreatePromptAsync_ShouldCreateNextVersionInactive()
    {
        // Arrange
        _prompts.Seed(new AssistantPrompt { Version = 1, Content = "v1", IsActive = true });

        // Act
        var created = await CreateService().CreatePromptAsync(
            new AssistantPromptCreateRequestDto { Content = "  Novo prompt  ", Notes = "  mais curto " }, "admin");

        // Assert: criar não ativa; a versão 1 continua ativa
        Assert.Equal(2, created.Version);
        Assert.False(created.IsActive);
        Assert.Equal("Novo prompt", created.Content);
        Assert.Equal("mais curto", created.Notes);
        Assert.Equal("admin", created.CreatedBy);
        Assert.Equal(1, (await _prompts.GetActiveAsync())!.Version);
    }

    [Fact]
    public async Task CreatePromptAsync_WithBlankNotes_ShouldStoreNull()
    {
        // Act
        var created = await CreateService().CreatePromptAsync(new AssistantPromptCreateRequestDto { Content = "x", Notes = "  " }, "admin");

        // Assert
        Assert.Null(created.Notes);
        Assert.Equal(1, created.Version);
    }

    [Fact]
    public async Task GetPromptsAsync_ShouldReturnNewestFirst()
    {
        // Arrange
        _prompts.Seed(
            new AssistantPrompt { Version = 1, Content = "v1", IsActive = false },
            new AssistantPrompt { Version = 3, Content = "v3", IsActive = false },
            new AssistantPrompt { Version = 2, Content = "v2", IsActive = true });

        // Act
        var prompts = await CreateService().GetPromptsAsync();

        // Assert
        Assert.Equal([3, 2, 1], prompts.Select(p => p.Version));
        Assert.True(prompts.Single(p => p.Version == 2).IsActive);
    }

    [Fact]
    public async Task ActivatePromptAsync_ShouldActivateVersionAndDeactivatePrevious()
    {
        // Arrange
        _prompts.Seed(
            new AssistantPrompt { Version = 1, Content = "v1", IsActive = true },
            new AssistantPrompt { Version = 2, Content = "v2", IsActive = false });

        // Act
        var change = await CreateService().ActivatePromptAsync(2, "admin");

        // Assert: sempre exatamente uma ativa; as perguntas seguintes usam a versão 2
        Assert.Equal(1, change.Previous);
        Assert.Equal(2, change.Current);
        Assert.Equal([2], _prompts.All.Where(p => p.IsActive).Select(p => p.Version));
        Assert.Equal(2, (await _prompts.GetActiveAsync())!.Version);
    }

    [Fact]
    public async Task ActivatePromptAsync_ToOlderVersion_ShouldRollBack()
    {
        // Arrange
        _prompts.Seed(
            new AssistantPrompt { Version = 1, Content = "v1", IsActive = false },
            new AssistantPrompt { Version = 2, Content = "v2", IsActive = true });

        // Act
        var change = await CreateService().ActivatePromptAsync(1, "admin");

        // Assert
        Assert.Equal(2, change.Previous);
        Assert.Equal(1, (await _prompts.GetActiveAsync())!.Version);
        Assert.Single(_prompts.All, p => p.IsActive);
    }

    [Fact]
    public async Task ActivatePromptAsync_WhenAlreadyActive_ShouldKeepSingleActive()
    {
        // Arrange
        _prompts.Seed(new AssistantPrompt { Version = 1, Content = "v1", IsActive = true });

        // Act
        var change = await CreateService().ActivatePromptAsync(1, "admin");

        // Assert
        Assert.Equal(1, change.Previous);
        Assert.Equal(1, change.Current);
        Assert.Single(_prompts.All, p => p.IsActive);
    }

    [Fact]
    public async Task ActivatePromptAsync_WithUnknownVersion_ShouldThrowNotFoundWithoutChanges()
    {
        // Arrange
        _prompts.Seed(new AssistantPrompt { Version = 1, Content = "v1", IsActive = true });

        // Act & Assert
        await Assert.ThrowsAsync<KeyNotFoundException>(() => CreateService().ActivatePromptAsync(9, "admin"));
        Assert.Equal(1, (await _prompts.GetActiveAsync())!.Version);
        Assert.Equal(0, _prompts.ActivateCalls);
    }

    // --- Validators ---

    [Theory]
    [InlineData(Haiku, 1, 0.01, 1)]
    [InlineData(Sonnet, 50, 10000, 100)]
    [InlineData("claude-haiku-5-5 ", 5, 10, 10)]
    public void SettingsValidator_WithValuesInRange_ShouldAccept(string model, int quota, double cap, int threshold)
    {
        // Act
        var result = new AssistantSettingsUpdateValidator(_options).Validate(new AssistantSettingsUpdateRequestDto
        {
            Model = model, DailyQuota = quota, MonthlyCostCapUsd = (decimal)cap, ErrorAlertThresholdPercent = threshold
        });

        // Assert
        Assert.True(result.IsValid, string.Join("; ", result.Errors));
    }

    [Theory]
    [InlineData("gpt-4o", 5, 10, 10, "Escolha um modelo da tabela de preços: claude-haiku-5-5, claude-sonnet-5-5.")]
    [InlineData("", 5, 10, 10, "Escolha um modelo da tabela de preços: claude-haiku-5-5, claude-sonnet-5-5.")]
    [InlineData(Haiku, 0, 10, 10, "A cota diária deve ficar entre 1 e 50 perguntas.")]
    [InlineData(Haiku, 51, 10, 10, "A cota diária deve ficar entre 1 e 50 perguntas.")]
    [InlineData(Haiku, 5, 0, 10, "O teto de custo mensal deve ser maior que zero.")]
    [InlineData(Haiku, 5, -1, 10, "O teto de custo mensal deve ser maior que zero.")]
    [InlineData(Haiku, 5, 10001, 10, "O teto de custo mensal deve ser de no máximo US$ 10.000.")]
    [InlineData(Haiku, 5, 10, 0, "O limiar de alerta de erro deve ficar entre 1% e 100%.")]
    [InlineData(Haiku, 5, 10, 101, "O limiar de alerta de erro deve ficar entre 1% e 100%.")]
    public void SettingsValidator_WithInvalidValue_ShouldRejectWithMessage(string model, int quota, double cap, int threshold, string message)
    {
        // Act
        var result = new AssistantSettingsUpdateValidator(_options).Validate(new AssistantSettingsUpdateRequestDto
        {
            Model = model, DailyQuota = quota, MonthlyCostCapUsd = (decimal)cap, ErrorAlertThresholdPercent = threshold
        });

        // Assert
        Assert.False(result.IsValid);
        Assert.Contains(message, result.Errors.Select(e => e.ErrorMessage));
    }

    [Theory]
    [InlineData("", null, "Escreva o conteúdo do prompt.")]
    [InlineData("   ", null, "Escreva o conteúdo do prompt.")]
    public void PromptValidator_WithoutContent_ShouldReject(string content, string? notes, string message)
    {
        // Act
        var result = new AssistantPromptCreateValidator().Validate(new AssistantPromptCreateRequestDto { Content = content, Notes = notes });

        // Assert
        Assert.Contains(message, result.Errors.Select(e => e.ErrorMessage));
    }

    [Fact]
    public void PromptValidator_WithLimits_ShouldAcceptAtLimitAndRejectAbove()
    {
        var validator = new AssistantPromptCreateValidator();

        Assert.True(validator.Validate(new AssistantPromptCreateRequestDto
        {
            Content = new string('a', AssistantPromptCreateValidator.MaxContentLength),
            Notes = new string('n', AssistantPromptCreateValidator.MaxNotesLength)
        }).IsValid);
        Assert.False(validator.Validate(new AssistantPromptCreateRequestDto
        {
            Content = new string('a', AssistantPromptCreateValidator.MaxContentLength + 1)
        }).IsValid);
        Assert.False(validator.Validate(new AssistantPromptCreateRequestDto
        {
            Content = "ok",
            Notes = new string('n', AssistantPromptCreateValidator.MaxNotesLength + 1)
        }).IsValid);
    }

    // --- Configuração das duas APIs ---

    [Fact]
    public void BackofficeAndOperationalApis_ShouldShareTheSamePricingTable()
    {
        // Arrange: o Backoffice só aceita modelos da tabela; a API Operacional calcula o custo com ela
        var operational = LoadOptions("MoneyManager.Api.Operational");
        var backoffice = LoadOptions("MoneyManager.Api.Backoffice");

        // Assert
        Assert.NotEmpty(backoffice.Pricing);
        Assert.Equal(operational.Pricing.Keys.Order(), backoffice.Pricing.Keys.Order());
        foreach (var (model, price) in operational.Pricing)
        {
            var other = backoffice.Pricing[model];
            Assert.Equal(price.InputPerMillionTokens, other.InputPerMillionTokens);
            Assert.Equal(price.OutputPerMillionTokens, other.OutputPerMillionTokens);
            Assert.Equal(price.CacheWritePerMillionTokens, other.CacheWritePerMillionTokens);
            Assert.Equal(price.CacheReadPerMillionTokens, other.CacheReadPerMillionTokens);
        }
    }

    private static AssistantOptions LoadOptions(string apiProject)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "MoneyManager.sln")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        var configuration = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(directory!.FullName, "src", "APIs", apiProject, "appsettings.json"), optional: false)
            .Build();
        return configuration.GetSection(AssistantOptions.SectionName).Get<AssistantOptions>()!;
    }

    /// <summary>Repositório de prompts em memória, com a mesma regra de ativação do real.</summary>
    private sealed class InMemoryPromptRepository : IAssistantPromptRepository
    {
        private readonly List<AssistantPrompt> _items = [];

        public IReadOnlyList<AssistantPrompt> All => _items;
        public int ActivateCalls { get; private set; }

        public void Seed(params AssistantPrompt[] prompts) => _items.AddRange(prompts);

        public Task<AssistantPrompt?> GetActiveAsync()
            => Task.FromResult(_items.Where(p => p.IsActive).OrderByDescending(p => p.Version).FirstOrDefault());

        public Task<IReadOnlyList<AssistantPrompt>> GetAllVersionsAsync()
            => Task.FromResult<IReadOnlyList<AssistantPrompt>>(_items.OrderByDescending(p => p.Version).ToList());

        public Task<AssistantPrompt?> GetByVersionAsync(int version)
            => Task.FromResult(_items.FirstOrDefault(p => p.Version == version));

        public Task<AssistantPrompt> AddNextVersionAsync(AssistantPrompt prompt)
        {
            prompt.Version = _items.Count == 0 ? 1 : _items.Max(p => p.Version) + 1;
            _items.Add(prompt);
            return Task.FromResult(prompt);
        }

        public Task ActivateAsync(int version, DateTime updatedAtUtc)
        {
            ActivateCalls++;
            foreach (var prompt in _items)
                prompt.IsActive = prompt.Version == version;
            return Task.CompletedTask;
        }

        public Task<AssistantPrompt?> GetByIdAsync(string id) => throw new NotSupportedException();
        public Task<IEnumerable<AssistantPrompt>> GetAllAsync() => throw new NotSupportedException();
        public Task<IEnumerable<AssistantPrompt>> GetByUserIdAsync(string userId) => throw new NotSupportedException();
        public Task DeleteManyByUserIdAsync(string userId) => throw new NotSupportedException();
        public Task<long> CountByUserIdAsync(string userId) => throw new NotSupportedException();
        public Task<IReadOnlyList<string>> GetDistinctUserIdsAsync() => throw new NotSupportedException();
        public Task<long> DeleteManyByUserIdsAsync(IEnumerable<string> userIds) => throw new NotSupportedException();
        public Task<AssistantPrompt> AddAsync(AssistantPrompt entity) => throw new NotSupportedException();
        public Task<AssistantPrompt> UpdateAsync(AssistantPrompt entity) => throw new NotSupportedException();
        public Task DeleteAsync(string id) => throw new NotSupportedException();
    }
}
