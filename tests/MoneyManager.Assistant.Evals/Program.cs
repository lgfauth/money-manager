using System.Security.Cryptography;
using System.Text;
using FluentValidation;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.Services;
using MoneyManager.Application.Services.Assistant;
using MoneyManager.Assistant.Evals.Cases;
using MoneyManager.Assistant.Evals.Reporting;
using MoneyManager.Assistant.Evals.Running;
using MoneyManager.Assistant.Evals.Scoring;
using MoneyManager.Assistant.Evals.Seed;
using MoneyManager.Domain.Interfaces;
using MoneyManager.Infrastructure.Configuration;
using MoneyManager.Infrastructure.Data;
using MoneyManager.Infrastructure.Data.Migrations;
using MoneyManager.Infrastructure.Repositories;
using MoneyManager.Infrastructure.Services.AI;

Console.OutputEncoding = Encoding.UTF8;

EvalOptions options;
try
{
    options = EvalOptions.Parse(args);
}
catch (ArgumentException ex)
{
    Console.Error.WriteLine(ex.Message);
    Console.Error.WriteLine();
    Console.Error.WriteLine(EvalOptions.Usage);
    return 1;
}

if (options.ShowHelp)
{
    Console.WriteLine(EvalOptions.Usage);
    return 0;
}

using var cancellation = new CancellationTokenSource();
Console.CancelKeyPress += (_, eventArgs) =>
{
    // Ctrl+C: o caso em andamento é descartado; os concluídos ficam gravados para a retomada
    eventArgs.Cancel = true;
    cancellation.Cancel();
};

try
{
    return await EvalProgram.RunAsync(options, cancellation.Token);
}
catch (OperationCanceledException)
{
    Console.Error.WriteLine("Rodada interrompida. Os casos concluídos foram gravados; use --resume para continuar.");
    return 1;
}
catch (InvalidOperationException ex)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}

internal static class EvalProgram
{
    private const string PromptFileName = "prompt.txt";

    public static async Task<int> RunAsync(EvalOptions options, CancellationToken cancellationToken)
    {
        var baseDirectory = AppContext.BaseDirectory;
        var configuration = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(baseDirectory, "appsettings.operational.json"), optional: false)
            .AddEnvironmentVariables()
            .Build();

        var cases = EvalCaseLoader.Load(Path.Combine(baseDirectory, "cases.json"));
        var casesSha = Sha(File.ReadAllText(Path.Combine(baseDirectory, "cases.json")));
        var seed = EvalSeed.Build();
        var facts = new EvalFacts(seed);
        ValidateFacts(cases, facts);

        var outputRoot = options.OutputDirectory
                         ?? (options.Simulate
                             ? Path.Combine(Path.GetTempPath(), "moneymanager-evals")
                             : Path.Combine(FindRepositoryRoot(baseDirectory), "tests", "MoneyManager.Assistant.Evals", "reports"));

        var assistantOptions = configuration.GetSection(AssistantOptions.SectionName).Get<AssistantOptions>() ?? new AssistantOptions();
        var mongoSettings = new MongoSettings
        {
            ConnectionString = EnvironmentValidator.IsPlaceholder(configuration["MongoDB:ConnectionString"])
                ? new MongoSettings().ConnectionString
                : configuration["MongoDB:ConnectionString"]!,
            DatabaseName = options.Database
        };

        // Conferências antes de criar a pasta da rodada, para não deixar rodada vazia em caso de erro
        EvalDatabase.EnsureSafeName(mongoSettings.DatabaseName);
        if (!options.Simulate && !AnthropicSettings.FromConfiguration(configuration).IsConfigured)
            throw new InvalidOperationException("Defina Anthropic__ApiKey para a rodada real (ou use --simulate).");

        // Rodada nova ou retomada: modelo, prompt e casos precisam ser os mesmos do início
        EvalRunStore store;
        EvalPrompt prompt;
        if (options.ResumeRunId is { } runId)
        {
            store = EvalRunStore.Open(outputRoot, runId);
            if (store.Info.Simulated != options.Simulate)
                throw new InvalidOperationException(store.Info.Simulated
                    ? "Esta rodada é simulada: informe --simulate para continuar."
                    : "Esta rodada não é simulada: retome sem --simulate.");
            if (store.Info.CasesSha != casesSha)
                throw new InvalidOperationException("O cases.json mudou desde o início da rodada. Comece uma rodada nova.");
            EnsurePricing(assistantOptions, store.Info.Model);

            prompt = new EvalPrompt(store.Info.PromptVersion, File.ReadAllText(Path.Combine(store.Directory, PromptFileName)));
            if (Sha(prompt.Content) != store.Info.PromptSha)
                throw new InvalidOperationException($"O {PromptFileName} da rodada foi alterado. Comece uma rodada nova.");
        }
        else
        {
            var model = options.Model ?? EvalOptions.DefaultModel;
            EnsurePricing(assistantOptions, model);

            var version = options.PromptVersion ?? 1;
            var content = options.PromptFile is null
                ? Migration_20261201_01_AssistantDefaults.InitialPromptContent
                : File.ReadAllText(options.PromptFile);
            if (string.IsNullOrWhiteSpace(content))
                throw new InvalidOperationException("O arquivo do prompt está vazio.");
            prompt = new EvalPrompt(version, content);

            var info = new EvalRunInfo(
                $"{DateTime.UtcNow:yyyyMMdd-HHmm}-{model}-p{version}{(options.Simulate ? "-simulada" : string.Empty)}",
                model,
                version,
                Sha(content),
                casesSha,
                cases.Count,
                options.Simulate,
                DateTime.UtcNow);
            store = EvalRunStore.Create(outputRoot, info);
            File.WriteAllText(Path.Combine(store.Directory, PromptFileName), content);
        }

        await using var provider = BuildServices(configuration, assistantOptions, mongoSettings, cases, options.Simulate);

        Console.WriteLine($"Preparando o banco {mongoSettings.DatabaseName} e a seed...");
        using (var scope = provider.CreateScope())
        {
            await EvalDatabase.PrepareAsync(
                mongoSettings,
                scope.ServiceProvider.GetRequiredService<MongoContext>(),
                scope.ServiceProvider.GetRequiredService<IUnitOfWork>(),
                seed,
                store.Info.Model,
                prompt);
        }

        var results = store.LoadResults();
        var done = results.Select(result => result.CaseId).ToHashSet();
        var pending = cases.Where(item => !done.Contains(item.Id)).ToList();
        Console.WriteLine($"Rodada {store.Info.RunId}: {done.Count} casos já concluídos, {pending.Count} a executar.");

        foreach (var evalCase in pending)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var result = await RunCaseAsync(provider, seed.User.Id, evalCase, facts, cancellationToken);
            store.Append(result);
            results.Add(result);

            var position = cases.FindIndex(item => item.Id == evalCase.Id) + 1;
            Console.WriteLine($"[{position:00}/{cases.Count}] {evalCase.Id} {(result.Passed ? "ok   " : "FALHA")} " +
                              $"ferramenta {Mark(result.ToolCorrect)} argumentos {Mark(result.ArgumentsCorrect)} valor {Mark(result.ValueCorrect)} " +
                              $"| {result.Iterations} voltas | US$ {result.CostUsd ?? 0m:0.0000} | {result.Status}");
            if (!result.Passed)
            {
                foreach (var failure in result.Failures)
                    Console.WriteLine($"      - {failure}");
            }
        }

        store.WriteReport(EvalReport.Build(store.Info, cases, results, options.MinToolAccuracy));
        var summary = EvalSummary.From(results, cases.Count);
        Console.WriteLine();
        Console.WriteLine($"Acerto de ferramenta: {summary.ToolCorrect}/{summary.Completed} ({summary.ToolAccuracy:P1}); " +
                          $"argumentos: {summary.ArgumentsCorrect}/{summary.ArgumentsApplicable}; valor: {summary.ValueCorrect}/{summary.ValueApplicable}; " +
                          $"custo{(store.Info.Simulated ? " estimado" : string.Empty)}: US$ {summary.TotalCostUsd:0.0000}.");
        Console.WriteLine($"Relatório: {store.ReportPath}");

        return summary.ToolAccuracy >= options.MinToolAccuracy ? 0 : 3;
    }

    private static async Task<EvalCaseResult> RunCaseAsync(
        IServiceProvider provider,
        string userId,
        EvalCase evalCase,
        EvalFacts facts,
        CancellationToken cancellationToken)
    {
        using var scope = provider.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IAssistantService>();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var writer = new CollectingEventWriter();

        string? exception = null;
        try
        {
            await service.AskAsync(userId, conversationId: null, new AssistantAskRequestDto { Question = evalCase.Question }, writer, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            exception = $"{ex.GetType().Name}: {ex.Message}";
        }

        var message = writer.MessageId is { } messageId ? await unitOfWork.AssistantMessages.GetByIdAsync(messageId) : null;
        var answer = new EvalAnswer(
            message?.Status.ToString() ?? "Exception",
            message?.Content ?? exception ?? "Sem resposta gravada.",
            message?.ToolCalls.Select(call => new EvalToolCall(call.Name, call.ArgumentsJson, call.IsSuccess)).ToList() ?? [],
            message?.ActionProposals.Sum(proposal => proposal.Items.Count > 0 ? proposal.Items.Count : 1) ?? 0);
        var score = EvalScorer.Score(evalCase, answer, facts);

        return new EvalCaseResult(
            evalCase.Id,
            evalCase.Group,
            evalCase.Question,
            answer.Status,
            message?.ErrorCode,
            answer.Content,
            answer.ToolCalls,
            message?.Iterations ?? 0,
            message?.CostUsd,
            message?.LatencyMs ?? 0,
            message?.InputTokens ?? 0,
            message?.OutputTokens ?? 0,
            message?.CacheReadInputTokens ?? 0,
            message?.CacheCreationInputTokens ?? 0,
            score.ToolCorrect,
            score.ArgumentsCorrect,
            score.ValueCorrect,
            score.Passed,
            score.Failures,
            DateTime.UtcNow,
            answer.ProposedTransactions);
    }

    /// <summary>
    /// Mesma composição da API Operacional para o assistente, com três trocas: relógio fixo na data
    /// da seed, acesso sem cota nem consentimento e premium sempre ativo. Ferramentas e validators
    /// são registrados por varredura do assembly da Application, então uma ferramenta nova entra na
    /// avaliação sem mudar este projeto.
    /// </summary>
    private static ServiceProvider BuildServices(
        IConfiguration configuration,
        AssistantOptions assistantOptions,
        MongoSettings mongoSettings,
        IReadOnlyList<EvalCase> cases,
        bool simulate)
    {
        var services = new ServiceCollection();
        services.AddSingleton(configuration);
        services.AddLogging(builder => builder
            .AddSimpleConsole(console => console.SingleLine = true)
            .SetMinimumLevel(LogLevel.Warning));

        services.AddSingleton(mongoSettings);
        services.AddSingleton<MongoContext>();
        services.AddScoped<IUnitOfWork, UnitOfWork>();
        services.AddSingleton<TimeProvider>(new FixedTimeProvider(EvalSeed.Now));

        services.AddSingleton(assistantOptions);
        services.AddSingleton<IAssistantCostCalculator, AssistantCostCalculator>();

        var applicationAssembly = typeof(IAssistantTool).Assembly;
        foreach (var type in applicationAssembly.GetTypes().Where(type => type is { IsClass: true, IsAbstract: false }))
        {
            if (typeof(IAssistantTool).IsAssignableFrom(type))
                services.AddScoped(typeof(IAssistantTool), type);

            foreach (var validator in type.GetInterfaces().Where(item => item.IsGenericType && item.GetGenericTypeDefinition() == typeof(IValidator<>)))
                services.AddScoped(validator, type);
        }
        services.AddScoped<IToolRegistry, ToolRegistry>();

        if (simulate)
        {
            services.AddSingleton<ILlmClient>(new SimulatedLlmClient(cases));
        }
        else
        {
            services.AddAnthropicAssistantLlmClient(assistantOptions.MaxRetries, TimeSpan.FromSeconds(assistantOptions.TimeoutSeconds));
        }

        services.AddScoped<IAssistantAccessService, EvalAccessService>();
        services.AddScoped<ISubscriptionService, EvalSubscriptionService>();
        services.AddScoped<IAssistantService, AssistantService>();

        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    /// <summary>Todo fato dos casos precisa ser calculável com a seed antes de gastar com a API.</summary>
    private static void ValidateFacts(IEnumerable<EvalCase> cases, EvalFacts facts)
    {
        foreach (var evalCase in cases.Where(item => item.Value is not null))
        {
            foreach (var fact in evalCase.Value!.Money.Concat(evalCase.Value.Texts))
            {
                try
                {
                    facts.Compute(fact);
                }
                catch (InvalidOperationException ex)
                {
                    throw new InvalidOperationException($"Caso {evalCase.Id}: {ex.Message}", ex);
                }
            }
        }
    }

    private static void EnsurePricing(AssistantOptions assistantOptions, string model)
    {
        if (!new AssistantCostCalculator(assistantOptions).HasPricing(model))
            throw new InvalidOperationException($"Modelo \"{model}\" fora da tabela de preços (Assistant:Pricing).");
    }

    private static string FindRepositoryRoot(string start)
    {
        for (var directory = new DirectoryInfo(start); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "MoneyManager.sln")))
                return directory.FullName;
        }

        throw new InvalidOperationException("MoneyManager.sln não encontrado: informe a pasta dos relatórios com --output.");
    }

    private static string Sha(string content)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content))).ToLowerInvariant()[..12];

    private static string Mark(bool? value) => value switch { true => "✔", false => "✘", null => "-" };
}
