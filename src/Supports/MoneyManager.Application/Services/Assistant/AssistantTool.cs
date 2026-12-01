using System.Text.Json;
using FluentValidation;

namespace MoneyManager.Application.Services.Assistant;

/// <summary>
/// Base das ferramentas com argumentos tipados: converte o JSON do modelo em
/// <typeparamref name="TArgs"/>, valida com FluentValidation e só então executa. Argumento
/// malformado ou inválido vira resultado com erro para o modelo, nunca exceção.
/// </summary>
public abstract class AssistantTool<TArgs> : IAssistantTool where TArgs : class, new()
{
    private readonly IValidator<TArgs>? _validator;
    private JsonElement? _inputSchema;

    protected AssistantTool(IValidator<TArgs>? validator)
    {
        _validator = validator;
    }

    public abstract string Name { get; }

    public abstract string Description { get; }

    /// <summary>JSON Schema dos argumentos, em texto.</summary>
    protected abstract string InputSchemaJson { get; }

    public JsonElement InputSchema => _inputSchema ??= ParseSchema(InputSchemaJson);

    public string GetStatusLabel(JsonElement arguments)
        => TryBind(arguments, out var args) ? GetStatusLabel(args) : DefaultStatusLabel;

    /// <summary>Rótulo usado quando os argumentos não puderem ser lidos.</summary>
    protected abstract string DefaultStatusLabel { get; }

    protected virtual string GetStatusLabel(TArgs arguments) => DefaultStatusLabel;

    public async Task<AssistantToolResult> ExecuteAsync(ToolContext context, JsonElement arguments, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(context.UserId);

        if (!TryBind(arguments, out var args))
        {
            return AssistantToolResult.Error(
                AssistantToolErrorCodes.InvalidArguments,
                "Argumentos em formato inválido. Confira os tipos de cada campo no schema da ferramenta.");
        }

        if (_validator is not null)
        {
            var validation = await _validator.ValidateAsync(args, cancellationToken);
            if (!validation.IsValid)
            {
                var errors = string.Join(" ", validation.Errors.Select(error => error.ErrorMessage).Distinct());
                return AssistantToolResult.Error(AssistantToolErrorCodes.InvalidArguments, errors);
            }
        }

        return await ExecuteAsync(context, args, cancellationToken);
    }

    protected abstract Task<AssistantToolResult> ExecuteAsync(ToolContext context, TArgs arguments, CancellationToken cancellationToken);

    private static bool TryBind(JsonElement arguments, out TArgs args)
    {
        if (arguments.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
        {
            args = new TArgs();
            return true;
        }

        if (arguments.ValueKind != JsonValueKind.Object)
        {
            args = new TArgs();
            return false;
        }

        try
        {
            args = arguments.Deserialize<TArgs>(AssistantToolJson.Options) ?? new TArgs();
            return true;
        }
        catch (JsonException)
        {
            args = new TArgs();
            return false;
        }
    }

    private static JsonElement ParseSchema(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}
