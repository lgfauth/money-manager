using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using MoneyManager.Application.Services;
using TransactionSchedulerWorker.WorkerHost.DependencyInjection;
using TransactionSchedulerWorker.WorkerHost.Options;
using Xunit;

namespace MoneyManager.Tests.Worker;

public class InactivityNoticeScheduleOptionsTests
{
    [Fact]
    public void Defaults_AreTheDefinitionValues_AndValid()
    {
        // Arrange
        var options = new InactivityNoticeScheduleOptions();

        // Act
        var settings = options.ToSettings();
        var errors = options.GetValidationErrors();

        // Assert
        Assert.Empty(errors);
        Assert.Equal(10, options.Hour);
        Assert.Equal(0, options.Minute);
        Assert.Equal("E. South America Standard Time", options.TimeZoneId);
        Assert.Equal(45, settings.ReminderDays);
        Assert.Equal(60, settings.FinalNoticeDays);
        Assert.Equal(7, settings.MinDaysBetweenNotices);
        Assert.Equal(15, settings.DeletionGraceDays);
        Assert.Equal(50, settings.MaxEmailsPerRun);
    }

    [Fact]
    public void ToSettings_CopiesTheRules()
    {
        // Arrange
        var options = new InactivityNoticeScheduleOptions
        {
            ReminderDays = 30,
            FinalNoticeDays = 40,
            MinDaysBetweenNotices = 3,
            DeletionGraceDays = 20,
            MaxEmailsPerRun = 80,
        };

        // Act
        var settings = options.ToSettings();

        // Assert
        Assert.Equal(30, settings.ReminderDays);
        Assert.Equal(40, settings.FinalNoticeDays);
        Assert.Equal(3, settings.MinDaysBetweenNotices);
        Assert.Equal(20, settings.DeletionGraceDays);
        Assert.Equal(80, settings.MaxEmailsPerRun);
    }

    public static TheoryData<InactivityNoticeScheduleOptions, string> InvalidOptions => new()
    {
        { new InactivityNoticeScheduleOptions { Hour = 24 }, "InactivityNoticeSchedule:Hour" },
        { new InactivityNoticeScheduleOptions { Hour = -1 }, "InactivityNoticeSchedule:Hour" },
        { new InactivityNoticeScheduleOptions { Minute = 60 }, "InactivityNoticeSchedule:Minute" },
        { new InactivityNoticeScheduleOptions { LoopDelaySeconds = 4 }, "InactivityNoticeSchedule:LoopDelaySeconds" },
        { new InactivityNoticeScheduleOptions { LoopDelaySeconds = 3601 }, "InactivityNoticeSchedule:LoopDelaySeconds" },
        { new InactivityNoticeScheduleOptions { TimeZoneId = "Fuso/Inexistente" }, "InactivityNoticeSchedule:TimeZoneId" },
        { new InactivityNoticeScheduleOptions { ReminderDays = 0 }, "InactivityNoticeSchedule:ReminderDays" },
        { new InactivityNoticeScheduleOptions { FinalNoticeDays = 45 }, "InactivityNoticeSchedule:FinalNoticeDays" },
        { new InactivityNoticeScheduleOptions { MinDaysBetweenNotices = -1 }, "InactivityNoticeSchedule:MinDaysBetweenNotices" },
        { new InactivityNoticeScheduleOptions { DeletionGraceDays = 0 }, "InactivityNoticeSchedule:DeletionGraceDays" },
        { new InactivityNoticeScheduleOptions { MaxEmailsPerRun = 0 }, "InactivityNoticeSchedule:MaxEmailsPerRun" },
        { new InactivityNoticeScheduleOptions { MaxEmailsPerRun = InactivityNoticeSettings.MaxEmailsPerRunLimit + 1 }, "InactivityNoticeSchedule:MaxEmailsPerRun" },
    };

    [Theory]
    [MemberData(nameof(InvalidOptions))]
    public void GetValidationErrors_OutOfRange_NamesTheSectionAndField(InactivityNoticeScheduleOptions options, string expectedPrefix)
    {
        // Act
        var errors = options.GetValidationErrors();

        // Assert
        Assert.Single(errors);
        Assert.StartsWith(expectedPrefix, errors[0]);
    }

    [Fact]
    public void GetValidationErrors_WithoutTimeZone_UsesLocalAndIsValid()
    {
        // Arrange
        var options = new InactivityNoticeScheduleOptions { TimeZoneId = null };

        // Act / Assert
        Assert.Empty(options.GetValidationErrors());
    }

    [Fact]
    public void AddWorkerHost_InvalidSection_FailsWithClearMessage()
    {
        // Arrange — limite acima do máximo e aviso final antes do lembrete
        using var provider = BuildWorkerProvider(new Dictionary<string, string?>
        {
            ["InactivityNoticeSchedule:MaxEmailsPerRun"] = "5000",
            ["InactivityNoticeSchedule:FinalNoticeDays"] = "30",
        });

        // Act
        var ex = Assert.Throws<OptionsValidationException>(
            () => provider.GetRequiredService<IOptions<InactivityNoticeScheduleOptions>>().Value);

        // Assert
        Assert.Contains(ex.Failures, f => f.StartsWith("InactivityNoticeSchedule:MaxEmailsPerRun"));
        Assert.Contains(ex.Failures, f => f.StartsWith("InactivityNoticeSchedule:FinalNoticeDays"));
    }

    [Fact]
    public void AddWorkerHost_ValidSection_BindsValues()
    {
        // Arrange
        using var provider = BuildWorkerProvider(new Dictionary<string, string?>
        {
            ["InactivityNoticeSchedule:Hour"] = "11",
            ["InactivityNoticeSchedule:MaxEmailsPerRun"] = "80",
        });

        // Act
        var options = provider.GetRequiredService<IOptions<InactivityNoticeScheduleOptions>>().Value;

        // Assert
        Assert.Equal(11, options.Hour);
        Assert.Equal(80, options.MaxEmailsPerRun);
        Assert.Equal(45, options.ReminderDays);
    }

    [Fact]
    public void AddWorkerHost_RegistersTheInactivityNoticeChain()
    {
        // Arrange — sem a seção: valem os padrões
        using var provider = BuildWorkerProvider(new Dictionary<string, string?>());
        using var scope = provider.CreateScope();

        // Act
        var processor = scope.ServiceProvider.GetRequiredService<TransactionSchedulerWorker.WorkerHost.Services.InactivityNoticeProcessor>();
        var service = scope.ServiceProvider.GetRequiredService<IInactivityNoticeService>();

        // Assert
        Assert.NotNull(processor);
        Assert.IsType<InactivityNoticeService>(service);
    }

    [Fact]
    public void WorkerAppSettings_SectionMatchesTheDefaults()
    {
        // Arrange — appsettings.json real do Worker
        var configuration = new ConfigurationBuilder()
            .AddJsonFile(FindWorkerAppSettings(), optional: false)
            .Build();

        // Act
        var options = configuration.GetSection(InactivityNoticeScheduleOptions.SectionName).Get<InactivityNoticeScheduleOptions>();

        // Assert
        Assert.NotNull(options);
        Assert.Empty(options!.GetValidationErrors());
        Assert.Equal(10, options.Hour);
        Assert.Equal(0, options.Minute);
        Assert.Equal(45, options.ReminderDays);
        Assert.Equal(60, options.FinalNoticeDays);
        Assert.Equal(7, options.MinDaysBetweenNotices);
        Assert.Equal(15, options.DeletionGraceDays);
        Assert.Equal(50, options.MaxEmailsPerRun);
    }

    private static ServiceProvider BuildWorkerProvider(Dictionary<string, string?> values)
    {
        values.TryAdd("MongoDB:ConnectionString", "mongodb://localhost:27017");
        values.TryAdd("MongoDB:DatabaseName", "MoneyManagerTests");
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();

        var services = new ServiceCollection();
        services.AddLogging();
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
