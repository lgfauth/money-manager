"use client";

import { useEffect, useState } from "react";
import {
  AdminApiError,
  activateAssistantPrompt,
  createAssistantPrompt,
  getAssistantPrompts,
  getAssistantSettings,
  updateAssistantSettings,
  type AssistantPrompt,
  type AssistantSettings,
  type UpdateAssistantSettingsRequest,
} from "@/lib/admin-api";

// Lê a mensagem do corpo de erro da API ({ message, errors }); sem JSON, usa o texto.
function describeError(requestError: unknown, fallback: string): string {
  if (requestError instanceof AdminApiError && requestError.status === 403) {
    return "Seu papel permite apenas consultar. Somente Admin altera o assistente.";
  }

  if (!(requestError instanceof Error)) {
    return fallback;
  }

  try {
    const body = JSON.parse(requestError.message) as { message?: string; errors?: string[] };
    if (body.errors && body.errors.length > 0) {
      return body.errors.join(" ");
    }
    return body.message ?? fallback;
  } catch {
    return requestError.message || fallback;
  }
}

function formatDate(value: string): string {
  return new Date(value).toLocaleString("pt-BR");
}

function toForm(settings: AssistantSettings): UpdateAssistantSettingsRequest {
  return {
    enabled: settings.enabled,
    model: settings.model,
    dailyQuota: settings.dailyQuota,
    monthlyCostCapUsd: settings.monthlyCostCapUsd,
    errorAlertThresholdPercent: settings.errorAlertThresholdPercent,
  };
}

export default function AssistantSettingsPage() {
  const [settings, setSettings] = useState<AssistantSettings | null>(null);
  const [form, setForm] = useState<UpdateAssistantSettingsRequest | null>(null);
  const [prompts, setPrompts] = useState<AssistantPrompt[]>([]);
  const [isLoading, setIsLoading] = useState(true);
  const [isSaving, setIsSaving] = useState(false);
  const [activatingVersion, setActivatingVersion] = useState<number | null>(null);
  const [isCreating, setIsCreating] = useState(false);
  const [expandedVersion, setExpandedVersion] = useState<number | null>(null);
  const [newContent, setNewContent] = useState("");
  const [newNotes, setNewNotes] = useState("");
  const [error, setError] = useState<string | null>(null);
  const [message, setMessage] = useState<string | null>(null);

  // Carga inicial: o estado só muda depois da resposta (isLoading já começa verdadeiro)
  useEffect(() => {
    let cancelled = false;

    Promise.all([getAssistantSettings(), getAssistantPrompts()])
      .then(([loadedSettings, loadedPrompts]) => {
        if (cancelled) return;
        setSettings(loadedSettings);
        setForm(toForm(loadedSettings));
        setPrompts(loadedPrompts);
      })
      .catch((requestError: unknown) => {
        if (!cancelled) setError(describeError(requestError, "Erro ao carregar as configurações do assistente"));
      })
      .finally(() => {
        if (!cancelled) setIsLoading(false);
      });

    return () => {
      cancelled = true;
    };
  }, []);

  async function handleSave(event: React.FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!form) return;

    if (settings && settings.enabled !== form.enabled) {
      const question = form.enabled
        ? "Ligar o assistente para os usuários premium?"
        : "Desligar o assistente? As próximas perguntas serão recusadas.";
      if (!confirm(question)) return;
    }

    setIsSaving(true);
    setError(null);
    setMessage(null);

    try {
      const saved = await updateAssistantSettings(form);
      setSettings(saved);
      setForm(toForm(saved));
      setMessage("Configurações salvas. Valem a partir da próxima pergunta.");
    } catch (requestError) {
      setError(describeError(requestError, "Erro ao salvar as configurações"));
    } finally {
      setIsSaving(false);
    }
  }

  async function handleActivate(version: number) {
    if (!confirm(`Ativar a versão ${version} do prompt? As próximas perguntas passam a usá-la.`)) return;

    setActivatingVersion(version);
    setError(null);
    setMessage(null);

    try {
      const result = await activateAssistantPrompt(version);
      setPrompts(await getAssistantPrompts());
      setMessage(
        result.previousVersion === null
          ? `Versão ${result.activeVersion} ativada.`
          : `Versão ${result.activeVersion} ativada (antes: versão ${result.previousVersion}).`,
      );
    } catch (requestError) {
      setError(describeError(requestError, "Erro ao ativar a versão do prompt"));
    } finally {
      setActivatingVersion(null);
    }
  }

  async function handleCreate(event: React.FormEvent<HTMLFormElement>) {
    event.preventDefault();

    setIsCreating(true);
    setError(null);
    setMessage(null);

    try {
      const created = await createAssistantPrompt({ content: newContent, notes: newNotes || undefined });
      setPrompts(await getAssistantPrompts());
      setNewContent("");
      setNewNotes("");
      setMessage(`Versão ${created.version} criada, ainda desativada. Ative-a na lista quando quiser usá-la.`);
    } catch (requestError) {
      setError(describeError(requestError, "Erro ao criar a versão do prompt"));
    } finally {
      setIsCreating(false);
    }
  }

  function startFrom(prompt: AssistantPrompt) {
    setNewContent(prompt.content);
    setNewNotes(`Baseada na versão ${prompt.version}`);
  }

  const activePrompt = prompts.find((prompt) => prompt.isActive);

  return (
    <section className="stack">
      <article className="card">
        <h2>Assistente — Configurações</h2>
        <p className="muted">
          Alterações valem na próxima pergunta, sem reiniciar a API. Somente Admin altera; toda alteração fica na
          Auditoria.
        </p>
        {settings && (
          <p>
            <span className={`status-pill ${settings.enabled ? "success" : "failure"}`}>
              {settings.enabled ? "Ligado" : "Desligado"}
            </span>{" "}
            <span className="muted">
              Prompt ativo: {activePrompt ? `versão ${activePrompt.version}` : "nenhum"} · Última alteração por{" "}
              {settings.updatedBy || "—"} em {formatDate(settings.updatedAt)}
            </span>
          </p>
        )}
        {error && <p className="error">{error}</p>}
        {message && <p className="muted">{message}</p>}
      </article>

      {isLoading && (
        <article className="card">
          <p className="muted">Carregando...</p>
        </article>
      )}

      {!isLoading && form && settings && (
        <article className="card">
          <h2>Funcionamento e limites</h2>
          <form className="form-grid" onSubmit={handleSave}>
            <label className="field">
              <span>Assistente</span>
              <select
                value={form.enabled ? "on" : "off"}
                onChange={(event) => setForm({ ...form, enabled: event.target.value === "on" })}
              >
                <option value="off">Desligado</option>
                <option value="on">Ligado</option>
              </select>
            </label>
            <label className="field">
              <span>Modelo (apenas os da tabela de preços)</span>
              <select value={form.model} onChange={(event) => setForm({ ...form, model: event.target.value })}>
                {!settings.availableModels.includes(form.model) && (
                  <option value={form.model}>{form.model || "Selecione"} (fora da tabela)</option>
                )}
                {settings.availableModels.map((model) => (
                  <option key={model} value={model}>
                    {model}
                  </option>
                ))}
              </select>
            </label>
            <label className="field">
              <span>Cota diária por usuário (1 a 50 perguntas)</span>
              <input
                type="number"
                min={1}
                max={50}
                required
                value={form.dailyQuota}
                onChange={(event) => setForm({ ...form, dailyQuota: Number(event.target.value) })}
              />
            </label>
            <label className="field">
              <span>Teto de custo mensal (US$, maior que zero)</span>
              <input
                type="number"
                min={0.01}
                step={0.01}
                required
                value={form.monthlyCostCapUsd}
                onChange={(event) => setForm({ ...form, monthlyCostCapUsd: Number(event.target.value) })}
              />
            </label>
            <label className="field">
              <span>Limiar de alerta de erro do dia (%)</span>
              <input
                type="number"
                min={1}
                max={100}
                required
                value={form.errorAlertThresholdPercent}
                onChange={(event) => setForm({ ...form, errorAlertThresholdPercent: Number(event.target.value) })}
              />
            </label>
            <div className="actions">
              <button className="btn btn-primary" type="submit" disabled={isSaving}>
                {isSaving ? "Salvando..." : "Salvar configurações"}
              </button>
              <button className="btn" type="button" disabled={isSaving} onClick={() => setForm(toForm(settings))}>
                Descartar alterações
              </button>
            </div>
          </form>
        </article>
      )}

      {!isLoading && (
        <article className="card">
          <h2>Versões do prompt</h2>
          {prompts.length === 0 && <p className="muted">Nenhuma versão cadastrada.</p>}
          {prompts.length > 0 && (
            <div className="table-wrap">
              <table className="audit-table">
                <thead>
                  <tr>
                    <th>Versão</th>
                    <th>Situação</th>
                    <th>Anotação</th>
                    <th>Criada por</th>
                    <th>Criada em</th>
                    <th>Ações</th>
                  </tr>
                </thead>
                <tbody>
                  {prompts.map((prompt) => (
                    <tr key={prompt.id}>
                      <td>{prompt.version}</td>
                      <td>
                        <span className={`status-pill ${prompt.isActive ? "success" : ""}`}>
                          {prompt.isActive ? "Ativa" : "Inativa"}
                        </span>
                      </td>
                      <td>{prompt.notes || "—"}</td>
                      <td>{prompt.createdBy || "—"}</td>
                      <td>{formatDate(prompt.createdAt)}</td>
                      <td>
                        <div className="actions">
                          <button
                            className="btn"
                            type="button"
                            onClick={() => setExpandedVersion(expandedVersion === prompt.version ? null : prompt.version)}
                          >
                            {expandedVersion === prompt.version ? "Ocultar" : "Ver"}
                          </button>
                          <button className="btn" type="button" onClick={() => startFrom(prompt)}>
                            Copiar para nova
                          </button>
                          {!prompt.isActive && (
                            <button
                              className="btn btn-primary"
                              type="button"
                              disabled={activatingVersion !== null}
                              onClick={() => handleActivate(prompt.version)}
                            >
                              {activatingVersion === prompt.version ? "Ativando..." : "Ativar"}
                            </button>
                          )}
                        </div>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
          {expandedVersion !== null && (
            <div className="result-box">
              <p className="muted">Conteúdo da versão {expandedVersion}</p>
              <pre>{prompts.find((prompt) => prompt.version === expandedVersion)?.content}</pre>
            </div>
          )}
        </article>
      )}

      {!isLoading && (
        <article className="card">
          <h2>Nova versão do prompt</h2>
          <p className="muted">
            A versão nasce desativada. Antes de ativar uma versão nova, rode o conjunto de avaliação do assistente.
          </p>
          <form className="form-grid" onSubmit={handleCreate}>
            <label className="field">
              <span>Conteúdo (até 20.000 caracteres)</span>
              <textarea
                required
                maxLength={20000}
                rows={14}
                value={newContent}
                onChange={(event) => setNewContent(event.target.value)}
              />
            </label>
            <label className="field">
              <span>Anotação (opcional, até 500 caracteres)</span>
              <input maxLength={500} value={newNotes} onChange={(event) => setNewNotes(event.target.value)} />
            </label>
            <div className="actions">
              <button className="btn btn-primary" type="submit" disabled={isCreating || newContent.trim() === ""}>
                {isCreating ? "Criando..." : "Criar versão"}
              </button>
            </div>
          </form>
        </article>
      )}
    </section>
  );
}
