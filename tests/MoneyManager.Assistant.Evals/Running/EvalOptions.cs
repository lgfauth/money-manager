using System.Globalization;

namespace MoneyManager.Assistant.Evals.Running;

/// <summary>Opções da linha de comando.</summary>
public sealed class EvalOptions
{
    public const string DefaultModel = "claude-haiku-5-5";

    public string? Model { get; private set; }
    public int? PromptVersion { get; private set; }
    public string? PromptFile { get; private set; }
    public string? ResumeRunId { get; private set; }
    public bool Simulate { get; private set; }
    public string? OutputDirectory { get; private set; }
    public string Database { get; private set; } = EvalDatabase.DefaultName;
    public double MinToolAccuracy { get; private set; } = 0.9;
    public bool ShowHelp { get; private set; }

    public const string Usage = """
        Avaliação do assistente financeiro (especificação 009).

        Uso: dotnet run --project tests/MoneyManager.Assistant.Evals -- [opções]

          --model <id>              Modelo avaliado; precisa estar em Assistant:Pricing. Padrão: claude-haiku-5-5
          --prompt-version <n>      Versão do system prompt avaliada. Padrão: 1
          --prompt-file <arquivo>   Texto do prompt. Obrigatório para versão diferente de 1
                                    (a versão 1 é a da migração inicial).
          --resume <rodada>         Continua uma rodada interrompida, sem repetir os casos concluídos.
          --simulate                Sem chamar a API: modelo roteirizado, custo estimado.
          --output <pasta>          Pasta das rodadas. Padrão: tests/MoneyManager.Assistant.Evals/reports
                                    (na simulada: pasta temporária do sistema).
          --database <nome>         Banco do MongoDB, apagado a cada execução; precisa conter "eval".
                                    Padrão: MoneyManagerEvals
          --min-tool-accuracy <p>   Meta de acerto de ferramenta, de 0 a 1. Padrão: 0.9
          --help                    Mostra esta ajuda.

        Variáveis: Anthropic__ApiKey (rodada real) e MongoDB__ConnectionString (padrão mongodb://localhost:27017).
        Código de saída: 0 com a meta atingida, 3 abaixo da meta, 1 em erro.
        """;

    public static EvalOptions Parse(IReadOnlyList<string> args)
    {
        var options = new EvalOptions();
        for (var index = 0; index < args.Count; index++)
        {
            var arg = args[index];
            string Value() => index + 1 < args.Count ? args[++index] : throw new ArgumentException($"Falta o valor de {arg}.");

            switch (arg)
            {
                case "--model": options.Model = Value(); break;
                case "--prompt-version":
                    options.PromptVersion = int.TryParse(Value(), NumberStyles.None, CultureInfo.InvariantCulture, out var version) && version > 0
                        ? version
                        : throw new ArgumentException("--prompt-version precisa ser um número positivo.");
                    break;
                case "--prompt-file": options.PromptFile = Value(); break;
                case "--resume": options.ResumeRunId = Value(); break;
                case "--simulate": options.Simulate = true; break;
                case "--output": options.OutputDirectory = Value(); break;
                case "--database": options.Database = Value(); break;
                case "--min-tool-accuracy":
                    options.MinToolAccuracy = double.TryParse(Value(), NumberStyles.Float, CultureInfo.InvariantCulture, out var accuracy) && accuracy is >= 0 and <= 1
                        ? accuracy
                        : throw new ArgumentException("--min-tool-accuracy precisa estar entre 0 e 1.");
                    break;
                case "--help" or "-h": options.ShowHelp = true; break;
                default: throw new ArgumentException($"Opção desconhecida: {arg}.");
            }
        }

        if (options.ResumeRunId is not null && (options.Model is not null || options.PromptVersion is not null || options.PromptFile is not null))
            throw new ArgumentException("Na retomada, modelo e prompt vêm da rodada; não informe --model, --prompt-version nem --prompt-file.");

        if (options.ResumeRunId is null && options.PromptFile is null && (options.PromptVersion ?? 1) != 1)
            throw new ArgumentException("Para avaliar uma versão diferente da 1, informe o texto em --prompt-file.");

        return options;
    }
}
