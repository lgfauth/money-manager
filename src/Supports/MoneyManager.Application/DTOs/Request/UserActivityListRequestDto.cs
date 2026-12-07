namespace MoneyManager.Application.DTOs.Request;

/// <summary>Filtros da listagem de uso dos usuários no Backoffice.</summary>
public class UserActivityListRequestDto
{
    /// <summary>
    /// Faixa de inatividade: <c>all</c> (padrão), <c>last30</c>, <c>30to45</c>, <c>45to60</c>,
    /// <c>over60</c> ou <c>noRecord</c>.
    /// </summary>
    public string? Range { get; set; }

    /// <summary>Parte do nome ou do e-mail, sem diferenciar maiúsculas e minúsculas.</summary>
    public string? Search { get; set; }

    public int Page { get; set; } = 1;

    /// <summary>De 1 a 100; padrão 20.</summary>
    public int PageSize { get; set; } = 20;
}
