using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace MoneyManager.Application.Services.Assistant;

/// <summary>Definição de uma ferramenta enviada ao modelo.</summary>
public sealed record AssistantToolDefinition(string Name, string Description, JsonElement InputSchema);

/// <summary>
/// Catálogo das ferramentas do assistente, montado pelo DI a partir de todos os
/// <see cref="IAssistantTool"/> registrados. Ferramenta nova entra só no registro do DI, sem
/// alterar o loop do agente.
/// </summary>
public interface IToolRegistry
{
    /// <summary>Definições em ordem alfabética, estável entre chamadas (favorece o prompt caching).</summary>
    IReadOnlyList<AssistantToolDefinition> GetDefinitions();

    /// <summary>Rótulo amigável da ferramenta para a interface; genérico quando ela não existe.</summary>
    string GetStatusLabel(string toolName, JsonElement arguments);

    /// <summary>
    /// Executa a ferramenta pedida pelo modelo. Nunca lança exceção (exceto cancelamento): ferramenta
    /// inexistente, argumento inválido e falha interna viram resultado com erro para o modelo.
    /// </summary>
    Task<AssistantToolResult> ExecuteAsync(string toolName, ToolContext context, JsonElement arguments, CancellationToken cancellationToken);
}

public class ToolRegistry : IToolRegistry
{
    private const string GenericStatusLabel = "Consultando seus dados...";

    private readonly IReadOnlyDictionary<string, IAssistantTool> _tools;
    private readonly IReadOnlyList<AssistantToolDefinition> _definitions;
    private readonly ILogger<ToolRegistry> _logger;

    public ToolRegistry(IEnumerable<IAssistantTool> tools, ILogger<ToolRegistry> logger)
    {
        _logger = logger;
        var dictionary = new Dictionary<string, IAssistantTool>(StringComparer.Ordinal);

        foreach (var tool in tools)
        {
            if (!dictionary.TryAdd(tool.Name, tool))
                throw new InvalidOperationException($"Ferramenta do assistente registrada em duplicidade: {tool.Name}.");
        }

        _tools = dictionary;
        _definitions = dictionary.Values
            .OrderBy(tool => tool.Name, StringComparer.Ordinal)
            .Select(tool => new AssistantToolDefinition(tool.Name, tool.Description, tool.InputSchema))
            .ToList();
    }

    public IReadOnlyList<AssistantToolDefinition> GetDefinitions() => _definitions;

    public string GetStatusLabel(string toolName, JsonElement arguments)
        => _tools.TryGetValue(toolName, out var tool) ? tool.GetStatusLabel(arguments) : GenericStatusLabel;

    public async Task<AssistantToolResult> ExecuteAsync(
        string toolName,
        ToolContext context,
        JsonElement arguments,
        CancellationToken cancellationToken)
    {
        if (!_tools.TryGetValue(toolName, out var tool))
        {
            _logger.LogWarning("Assistente pediu ferramenta inexistente {ToolName}", AssistantToolFormat.Truncate(toolName, 64));
            return AssistantToolResult.Error(
                AssistantToolErrorCodes.UnknownTool,
                $"Ferramenta inexistente. Use uma destas: {string.Join(", ", _tools.Keys.Order(StringComparer.Ordinal))}.");
        }

        var stopwatch = Stopwatch.StartNew();
        try
        {
            var result = await tool.ExecuteAsync(context, arguments, cancellationToken);

            // Só nome, código e duração: nada de argumentos, descrições ou valores no log
            if (result.IsError)
            {
                _logger.LogInformation(
                    "Ferramenta {ToolName} devolveu erro ao modelo com {ErrorCode} em {DurationMs} ms",
                    tool.Name, result.ErrorCode, stopwatch.ElapsedMilliseconds);
            }

            return result;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Falha na ferramenta {ToolName} com {ErrorCode} em {DurationMs} ms",
                tool.Name, AssistantToolErrorCodes.ToolFailed, stopwatch.ElapsedMilliseconds);

            return AssistantToolResult.Error(
                AssistantToolErrorCodes.ToolFailed,
                "Não foi possível consultar os dados agora. Informe ao usuário que houve uma falha temporária.");
        }
    }
}
