using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using MoneyManager.Application.Services;
using NSubstitute;
using TransactionSchedulerWorker.WorkerHost.DependencyInjection;
using TransactionSchedulerWorker.WorkerHost.Options;
using TransactionSchedulerWorker.WorkerHost.Services;
using Xunit;

namespace MoneyManager.Tests.Worker;

public class InactiveAccountDeletionWorkerSetupTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 15, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(15, true)]
    [InlineData(3600, true)]
    [InlineData(3601, false)]
    public void IsValid_ShouldAcceptOnlyTheIntervalRange(int seconds, bool expected)
    {
        // Act
        var valid = new InactiveAccountDeletionOptions { PollIntervalSeconds = seconds }.IsValid();

        // Assert
        Assert.Equal(expected, valid);
    }

    [Fact]
    public void AddWorkerHost_WithIntervalOutOfRange_ShouldFailWithClearMessage()
    {
        // Arrange
        using var provider = BuildWorkerProvider(new Dictionary<string, string?>
        {
            ["InactiveAccountDeletion:PollIntervalSeconds"] = "0",
        });

        // Act
        var ex = Assert.Throws<OptionsValidationException>(
            () => provider.GetRequiredService<IOptions<InactiveAccountDeletionOptions>>().Value);

        // Assert
        Assert.Contains(ex.Failures, f => f.StartsWith("InactiveAccountDeletion:PollIntervalSeconds"));
    }

    [Fact]
    public void AddWorkerHost_ShouldRegisterTheDeletionChainAndTheHostedWorker()
    {
        // Arrange — sem a seção: vale o padrão
        using var provider = BuildWorkerProvider(new Dictionary<string, string?>());
        using var scope = provider.CreateScope();

        // Act
        var options = provider.GetRequiredService<IOptions<InactiveAccountDeletionOptions>>().Value;
        var processor = scope.ServiceProvider.GetRequiredService<InactiveAccountDeletionProcessor>();
        var service = scope.ServiceProvider.GetRequiredService<IInactiveAccountDeletionProcessingService>();
        var accountDeletion = scope.ServiceProvider.GetRequiredService<IAccountDeletionService>();
        var hostedServices = provider.GetServices<IHostedService>();

        // Assert
        Assert.Equal(15, options.PollIntervalSeconds);
        Assert.NotNull(processor);
        Assert.IsType<InactiveAccountDeletionProcessingService>(service);
        Assert.IsType<AccountDeletionService>(accountDeletion);
        Assert.Contains(hostedServices, s => s is InactiveAccountDeletionWorker);
    }

    [Fact]
    public void WorkerAppSettings_ShouldHaveTheSectionWithTheDefaultInterval()
    {
        // Arrange — appsettings.json real do Worker
        var configuration = new ConfigurationBuilder()
            .AddJsonFile(FindWorkerAppSettings(), optional: false)
            .Build();

        // Act
        var options = configuration.GetSection(InactiveAccountDeletionOptions.SectionName).Get<InactiveAccountDeletionOptions>();

        // Assert
        Assert.NotNull(options);
        Assert.Equal(15, options!.PollIntervalSeconds);
    }

    [Fact]
    public async Task Processor_ShouldUseTheCurrentTimeAndTheFixedRules()
    {
        // Arrange
        var service = Substitute.For<IInactiveAccountDeletionProcessingService>();
        var timeProvider = Substitute.For<ITimeProvider>();
        timeProvider.GetUtcNow().Returns(Now);
        service.ProcessPendingAsync(Arg.Any<DateTime>(), Arg.Any<InactiveAccountDeletionProcessingSettings>(), Arg.Any<CancellationToken>())
            .Returns(new InactiveAccountDeletionProcessingSummary(0, 0, 0, 0, 0));
        var processor = new InactiveAccountDeletionProcessor(service, timeProvider);

        // Act
        await processor.HasPendingWorkAsync();
        await processor.ProcessAsync(CancellationToken.None);

        // Assert
        await service.Received(1).HasPendingWorkAsync(
            Arg.Is<DateTime>(d => d == Now.UtcDateTime && d.Kind == DateTimeKind.Utc),
            Arg.Is<InactiveAccountDeletionProcessingSettings>(s =>
                s.StuckAfter == TimeSpan.FromMinutes(10) && s.MaxAttempts == 3 && s.MaxRequestsPerCycle == 5));
        await service.Received(1).ProcessPendingAsync(
            Now.UtcDateTime, Arg.Any<InactiveAccountDeletionProcessingSettings>(), Arg.Any<CancellationToken>());
    }

    private static ServiceProvider BuildWorkerProvider(Dictionary<string, string?> values)
    {
        values.TryAdd("MongoDB:ConnectionString", "mongodb://localhost:27017");
        values.TryAdd("MongoDB:DatabaseName", "MoneyManagerTests");
        values.TryAdd("Email:Provider", "Log");
        values.TryAdd("Email:WebBaseUrl", "http://localhost:3000");
        values.TryAdd("Email:ApiBaseUrl", "http://localhost:5000");
        values.TryAdd("Encryption:Key", "AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8gISIjJCUmJygpKissLS4v");
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();

        var services = new ServiceCollection();
        services.AddLogging();
        // O host real registra a configuração; aqui é preciso registrar à mão
        services.AddSingleton<IConfiguration>(configuration);
        services.AddWorkerHost(configuration);
        return services.BuildServiceProvider();
    }

    private static string FindWorkerAppSettings()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "MoneyManager.sln")))
            directory = directory.Parent;

        Assert.NotNull(directory);
        return Path.Combine(directory!.FullName, "src", "Workers", "MoneyManager.Worker.Operational", "appsettings.json");
    }
}
