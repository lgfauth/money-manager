namespace MoneyManager.Application.Services.Assistant;

/// <summary>
/// Teto de transações que uma resposta do assistente pode propor alterar (especificação 010),
/// somando todas as ferramentas de escrita. O <see cref="AssistantService"/> cria um por pergunta, com
/// <see cref="AssistantOptions.MaxRecategorizationsPerAnswer"/>, e o entrega às ferramentas pelo
/// <see cref="ToolContext"/>. O controle fica no servidor: o limite não depende de o modelo obedecer à
/// descrição da ferramenta. As reservas são atômicas porque as ferramentas de uma volta rodam em
/// paralelo.
/// </summary>
public sealed class AssistantProposalBudget
{
    /// <summary>Teto usado quando a configuração não traz um valor válido (menor que 1).</summary>
    public const int DefaultLimit = 18;

    private int _used;

    public AssistantProposalBudget(int limit)
    {
        Limit = limit >= 1 ? limit : DefaultLimit;
    }

    /// <summary>Transações que a resposta pode propor no total.</summary>
    public int Limit { get; }

    /// <summary>Transações já reservadas por propostas desta resposta.</summary>
    public int Used => Volatile.Read(ref _used);

    public int Remaining => Math.Max(0, Limit - Used);

    /// <summary>
    /// Reserva até <paramref name="requested"/> transações e devolve quantas couberam (zero quando o
    /// teto já foi atingido). Reservas simultâneas nunca passam do teto.
    /// </summary>
    public int TryReserve(int requested)
    {
        if (requested <= 0)
            return 0;

        while (true)
        {
            var used = Volatile.Read(ref _used);
            var granted = Math.Min(requested, Limit - used);
            if (granted <= 0)
                return 0;

            if (Interlocked.CompareExchange(ref _used, used + granted, used) == used)
                return granted;
        }
    }

    /// <summary>Devolve uma reserva que não virou proposta (por exemplo, falha ao gravar).</summary>
    public void Release(int count)
    {
        if (count <= 0)
            return;

        while (true)
        {
            var used = Volatile.Read(ref _used);
            var next = Math.Max(0, used - count);
            if (Interlocked.CompareExchange(ref _used, next, used) == used)
                return;
        }
    }

    /// <summary>
    /// Mensagem de erro para o modelo quando o teto foi atingido: nada foi proposto e o usuário
    /// precisa ser avisado.
    /// </summary>
    public string LimitReachedMessage()
        => $"Limite de {Limit} transações propostas por resposta atingido. Nada foi proposto para esta " +
           "transação. Não tente propor outras nesta resposta: avise o usuário quantas transações ficaram " +
           "sem proposta e que ele pode pedir de novo depois de confirmar as mudanças desta resposta.";
}
