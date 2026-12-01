using MongoDB.Driver;
using MoneyManager.Assistant.Evals.Seed;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Interfaces;
using MoneyManager.Infrastructure.Data;
using MoneyManager.Infrastructure.Data.Migrations;
using MoneyManager.Infrastructure.Repositories;

namespace MoneyManager.Assistant.Evals.Running;

/// <summary>Prompt avaliado: a versão e o texto (da migração, para a versão 1, ou de um arquivo).</summary>
public sealed record EvalPrompt(int Version, string Content);

/// <summary>
/// Banco próprio da avaliação: apagado e recriado a cada execução (migrações, índices, seed,
/// assistente ligado com o modelo pedido e só o prompt avaliado, ativo). Por segurança, o nome do
/// banco precisa conter "eval", para nunca apagar um banco de verdade.
/// </summary>
public static class EvalDatabase
{
    public const string DefaultName = "MoneyManagerEvals";

    public static void EnsureSafeName(string databaseName)
    {
        if (!databaseName.Contains("eval", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(
                $"O banco \"{databaseName}\" não parece ser de avaliação: o nome precisa conter \"eval\", porque ele é apagado a cada execução.");
    }

    public static async Task PrepareAsync(
        MongoSettings settings,
        MongoContext context,
        IUnitOfWork unitOfWork,
        EvalSeedData seed,
        string model,
        EvalPrompt prompt)
    {
        EnsureSafeName(settings.DatabaseName);

        await new MongoClient(settings.ConnectionString).DropDatabaseAsync(settings.DatabaseName);
        await context.RunMigrationsAsync();
        await context.CreateIndexesAsync();

        await unitOfWork.Users.AddAsync(seed.User);
        await unitOfWork.UserSettings.AddAsync(seed.Settings);
        foreach (var category in seed.Categories)
            await unitOfWork.Categories.AddAsync(category);
        foreach (var account in seed.Accounts)
            await unitOfWork.Accounts.AddAsync(account);
        foreach (var card in seed.Cards)
            await unitOfWork.CreditCards.AddAsync(card);
        foreach (var invoice in seed.Invoices)
            await unitOfWork.CreditCardInvoices.AddAsync(invoice);
        foreach (var transaction in seed.Transactions)
            await unitOfWork.Transactions.AddAsync(transaction);
        foreach (var item in seed.CardItems)
            await unitOfWork.CreditCardTransactions.AddAsync(item);

        var assistantSettings = await unitOfWork.AssistantSettings.GetAsync()
                                ?? Migration_20261201_01_AssistantDefaults.BuildDefaultSettings(EvalSeed.Now.UtcDateTime);
        assistantSettings.Enabled = true;
        assistantSettings.Model = model;
        assistantSettings.UpdatedBy = "eval";
        await unitOfWork.AssistantSettings.SaveAsync(assistantSettings);

        // Só o prompt avaliado, ativo: o banco é descartável
        var prompts = context.GetCollection<AssistantPrompt>(AssistantPromptRepository.CollectionName);
        await prompts.DeleteManyAsync(Builders<AssistantPrompt>.Filter.Empty);
        await prompts.InsertOneAsync(new AssistantPrompt
        {
            Version = prompt.Version,
            Content = prompt.Content,
            IsActive = true,
            Notes = "Prompt avaliado.",
            CreatedBy = "eval",
            CreatedAt = EvalSeed.Now.UtcDateTime,
            UpdatedAt = EvalSeed.Now.UtcDateTime
        });

        await unitOfWork.SaveChangesAsync();
    }
}
