using MoneyManager.Domain.Entities;

namespace MoneyManager.Domain.Interfaces;

/// <summary>
/// Documento único de configurações do assistente (coleção <c>assistant_settings</c>).
/// Não segue <see cref="IRepository{T}"/> porque não há usuário nem lista: só ler e gravar.
/// </summary>
public interface IAssistantSettingsRepository
{
    /// <summary>Configurações atuais, ou nulas se o documento ainda não foi criado.</summary>
    Task<AssistantSettings?> GetAsync();

    /// <summary>Grava as configurações, criando o documento se não existir.</summary>
    Task SaveAsync(AssistantSettings settings);
}
