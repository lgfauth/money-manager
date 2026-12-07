"use client";

import { useEffect, useRef, useState } from "react";
import Link from "next/link";
import { useParams } from "next/navigation";
import {
  AdminApiError,
  getEmailTemplate,
  previewEmailTemplate,
  sendEmailTemplateTest,
  updateEmailTemplate,
} from "@/lib/admin-api";
import type { EmailTemplateDto, EmailTemplatePreviewDto } from "@/types/email-template";

// Espera depois da última tecla antes de pedir a pré-visualização
const PREVIEW_DELAY_MS = 600;

type PreviewTab = "html" | "text";

// Mensagens do corpo de erro da API ({ message, errors }); sem JSON, usa o texto ou a mensagem padrão.
function parseApiErrors(requestError: unknown, fallback: string): string[] {
  if (!(requestError instanceof Error)) return [fallback];

  try {
    const body = JSON.parse(requestError.message) as { message?: string; errors?: string[] };
    if (body.errors && body.errors.length > 0) return body.errors;
    return [body.message ?? fallback];
  } catch {
    return [requestError.message || fallback];
  }
}

function isForbidden(requestError: unknown): boolean {
  return requestError instanceof AdminApiError && requestError.status === 403;
}

function formatDate(value: string | null): string {
  return value ? new Date(value).toLocaleString("pt-BR") : "—";
}

function formatUpdatedBy(value: string | null): string {
  if (!value) return "—";
  return value === "system" ? "Sistema (padrão)" : value;
}

export default function EmailTemplateEditorPage() {
  const params = useParams<{ type: string }>();
  const type = decodeURIComponent(params.type);

  const [template, setTemplate] = useState<EmailTemplateDto | null>(null);
  const [subject, setSubject] = useState("");
  const [markdown, setMarkdown] = useState("");
  const [isLoading, setIsLoading] = useState(true);
  const [loadError, setLoadError] = useState<string | null>(null);

  const [preview, setPreview] = useState<EmailTemplatePreviewDto | null>(null);
  const [previewErrors, setPreviewErrors] = useState<string[]>([]);
  const [isPreviewing, setIsPreviewing] = useState(false);
  const [previewTab, setPreviewTab] = useState<PreviewTab>("html");

  const [isSaving, setIsSaving] = useState(false);
  const [saveErrors, setSaveErrors] = useState<string[]>([]);
  const [saveMessage, setSaveMessage] = useState<string | null>(null);

  const [testEmail, setTestEmail] = useState("");
  const [isSendingTest, setIsSendingTest] = useState(false);
  const [testError, setTestError] = useState<string | null>(null);
  const [testMessage, setTestMessage] = useState<string | null>(null);

  const markdownRef = useRef<HTMLTextAreaElement>(null);

  const isDirty = template !== null && (subject !== template.subject || markdown !== template.markdown);

  // Carga inicial: o estado só muda depois da resposta (isLoading já começa verdadeiro)
  useEffect(() => {
    let cancelled = false;

    getEmailTemplate(type)
      .then((loaded) => {
        if (cancelled) return;
        setTemplate(loaded);
        setSubject(loaded.subject);
        setMarkdown(loaded.markdown);
      })
      .catch((requestError: unknown) => {
        if (cancelled) return;
        setLoadError(
          requestError instanceof AdminApiError && requestError.status === 404
            ? "Template de e-mail não encontrado."
            : "Não foi possível carregar o template de e-mail.",
        );
      })
      .finally(() => {
        if (!cancelled) setIsLoading(false);
      });

    return () => {
      cancelled = true;
    };
  }, [type]);

  // Pré-visualização automática do texto em edição, sem salvar; a resposta antiga é descartada
  useEffect(() => {
    if (!template) return;
    let cancelled = false;

    const timer = window.setTimeout(() => {
      setIsPreviewing(true);
      previewEmailTemplate(type, { subject, markdown })
        .then((result) => {
          if (cancelled) return;
          setPreview(result);
          setPreviewErrors([]);
        })
        .catch((requestError: unknown) => {
          if (!cancelled) setPreviewErrors(parseApiErrors(requestError, "Não foi possível montar a pré-visualização."));
        })
        .finally(() => {
          if (!cancelled) setIsPreviewing(false);
        });
    }, PREVIEW_DELAY_MS);

    return () => {
      cancelled = true;
      window.clearTimeout(timer);
    };
  }, [type, template, subject, markdown]);

  // Avisa antes de sair da página com alterações não salvas
  useEffect(() => {
    if (!isDirty) return;
    const warn = (event: BeforeUnloadEvent) => event.preventDefault();
    window.addEventListener("beforeunload", warn);
    return () => window.removeEventListener("beforeunload", warn);
  }, [isDirty]);

  function insertPlaceholder(name: string) {
    const textarea = markdownRef.current;
    const token = `{{${name}}}`;
    const start = textarea?.selectionStart ?? markdown.length;
    const end = textarea?.selectionEnd ?? markdown.length;

    setMarkdown(markdown.slice(0, start) + token + markdown.slice(end));

    // Devolve o foco ao editor com o cursor depois do placeholder inserido
    window.requestAnimationFrame(() => {
      if (!textarea) return;
      textarea.focus();
      textarea.setSelectionRange(start + token.length, start + token.length);
    });
  }

  async function handleSave(event: React.FormEvent<HTMLFormElement>) {
    event.preventDefault();

    setIsSaving(true);
    setSaveErrors([]);
    setSaveMessage(null);

    try {
      const saved = await updateEmailTemplate(type, { subject, markdown });
      setTemplate(saved);
      setSubject(saved.subject);
      setMarkdown(saved.markdown);
      setSaveMessage("Template salvo. O próximo e-mail deste tipo já usa o texto novo.");
    } catch (requestError) {
      // O texto digitado continua no formulário para ser corrigido
      setSaveErrors(
        isForbidden(requestError)
          ? ["Somente Admin pode salvar templates de e-mail. Seu papel permite consultar e pré-visualizar."]
          : parseApiErrors(requestError, "Erro ao salvar o template."),
      );
    } finally {
      setIsSaving(false);
    }
  }

  function handleDiscard() {
    if (!template) return;
    setSubject(template.subject);
    setMarkdown(template.markdown);
    setSaveErrors([]);
    setSaveMessage(null);
  }

  async function handleSendTest(event: React.FormEvent<HTMLFormElement>) {
    event.preventDefault();

    setIsSendingTest(true);
    setTestError(null);
    setTestMessage(null);

    try {
      await sendEmailTemplateTest(type, testEmail.trim());
      setTestMessage(
        "E-mail de teste colocado na fila. O Worker o envia em alguns segundos, com o template salvo e os dados de exemplo.",
      );
    } catch (requestError) {
      setTestError(
        isForbidden(requestError)
          ? "Somente Admin pode enviar e-mails de teste."
          : parseApiErrors(requestError, "Erro ao enviar o e-mail de teste.").join(" "),
      );
    } finally {
      setIsSendingTest(false);
    }
  }

  if (isLoading) {
    return (
      <section className="stack">
        <article className="card">
          <p className="muted">Carregando...</p>
        </article>
      </section>
    );
  }

  if (loadError || !template) {
    return (
      <section className="stack">
        <article className="card">
          <p className="error">{loadError ?? "Template de e-mail não encontrado."}</p>
          <Link href="/email-templates" className="btn">
            &larr; Voltar para E-mails
          </Link>
        </article>
      </section>
    );
  }

  const required = new Set(template.requiredPlaceholders);

  return (
    <section className="stack">
      <article className="card">
        <div className="actions" style={{ alignItems: "center" }}>
          <Link href="/email-templates" className="btn">
            &larr; Voltar
          </Link>
          <h2 style={{ margin: 0 }}>{template.displayName}</h2>
          <span className={`status-pill ${template.isDefault ? "" : "success"}`}>
            {template.isDefault ? "Padrão" : "Editado"}
          </span>
          {isDirty && <span className="status-pill failure">Alterações não salvas</span>}
        </div>
        <p className="muted">
          <span className="code-inline">{template.type}</span> · Última alteração em {formatDate(template.updatedAt)} por{" "}
          {formatUpdatedBy(template.updatedBy)}
        </p>
        <p className="muted">
          O cabeçalho com a marca e o rodapé de mensagem automática são fixos. Qualquer papel pode pré-visualizar;
          somente Admin salva e envia teste.
        </p>
      </article>

      <div className="email-editor-grid">
        <article className="card">
          <h2>Conteúdo</h2>
          <form className="form-grid" onSubmit={handleSave}>
            <label className="field">
              <span>Assunto (uma linha, até 200 caracteres)</span>
              <input maxLength={200} value={subject} onChange={(event) => setSubject(event.target.value)} />
            </label>

            <div className="field">
              <span>Placeholders (clique para inserir no conteúdo; * obrigatório no conteúdo)</span>
              <div className="actions">
                {template.allowedPlaceholders.map((name) => (
                  <button
                    key={name}
                    type="button"
                    className={`btn code-inline ${required.has(name) ? "btn-selected" : ""}`}
                    onClick={() => insertPlaceholder(name)}
                  >
                    {`{{${name}}}`}
                    {required.has(name) ? " *" : ""}
                  </button>
                ))}
              </div>
            </div>

            <label className="field">
              <span>Conteúdo em Markdown (até 20.000 caracteres)</span>
              <textarea
                ref={markdownRef}
                rows={18}
                maxLength={20000}
                value={markdown}
                onChange={(event) => setMarkdown(event.target.value)}
                style={{ fontFamily: "var(--font-geist-mono), monospace", fontSize: 13 }}
              />
            </label>
            <p className="muted" style={{ margin: 0 }}>
              Use **negrito**, listas com hífen e links como [texto]({"{{link}}"}). HTML digitado aparece como texto.
            </p>

            {saveErrors.length > 0 && (
              <div className="alert" role="alert">
                {saveErrors.length === 1 ? (
                  saveErrors[0]
                ) : (
                  <ul style={{ margin: 0, paddingLeft: 18 }}>
                    {saveErrors.map((message) => (
                      <li key={message}>{message}</li>
                    ))}
                  </ul>
                )}
              </div>
            )}
            {saveMessage && <p className="muted">{saveMessage}</p>}

            <div className="actions">
              <button className="btn btn-primary" type="submit" disabled={isSaving || !isDirty}>
                {isSaving ? "Salvando..." : "Salvar template"}
              </button>
              <button className="btn" type="button" disabled={isSaving || !isDirty} onClick={handleDiscard}>
                Descartar alterações
              </button>
            </div>
          </form>
        </article>

        <article className="card">
          <h2>Pré-visualização com dados de exemplo</h2>
          <div className="tabs">
            <button
              type="button"
              className={`link-button tab ${previewTab === "html" ? "tab-active" : ""}`}
              onClick={() => setPreviewTab("html")}
            >
              HTML
            </button>
            <button
              type="button"
              className={`link-button tab ${previewTab === "text" ? "tab-active" : ""}`}
              onClick={() => setPreviewTab("text")}
            >
              Texto puro
            </button>
          </div>

          {isPreviewing && <p className="muted">Atualizando pré-visualização...</p>}

          {previewErrors.length > 0 && (
            <div className="alert" role="status">
              <p style={{ margin: "0 0 6px" }}>A pré-visualização não foi atualizada:</p>
              <ul style={{ margin: 0, paddingLeft: 18 }}>
                {previewErrors.map((message) => (
                  <li key={message}>{message}</li>
                ))}
              </ul>
            </div>
          )}

          {preview && (
            <>
              <p>
                <strong>Assunto:</strong> {preview.subject}
              </p>
              {previewTab === "html" ? (
                // sandbox vazio: sem scripts, formulários ou acesso à página do portal
                <iframe
                  title="Pré-visualização do e-mail em HTML"
                  sandbox=""
                  srcDoc={preview.html}
                  className="email-preview-frame"
                />
              ) : (
                <div className="result-box">
                  <pre>{preview.text}</pre>
                </div>
              )}
            </>
          )}
          {!preview && !isPreviewing && previewErrors.length === 0 && (
            <p className="muted">A pré-visualização aparece aqui.</p>
          )}
        </article>
      </div>

      <article className="card">
        <h2>Envio de teste</h2>
        <p className="muted">
          Envia este tipo de e-mail com o template <strong>salvo</strong> e os dados de exemplo. Alterações não salvas
          não entram no teste. Enquanto o provedor do Worker for &quot;Log&quot;, nada é enviado: o envio só aparece no
          log do Worker.
        </p>
        {isDirty && <p className="error">Há alterações não salvas: salve antes para testá-las.</p>}
        <form className="actions" onSubmit={handleSendTest} style={{ alignItems: "flex-end" }}>
          <label className="field" style={{ minWidth: 280 }}>
            <span>E-mail que recebe o teste</span>
            <input
              type="email"
              required
              maxLength={254}
              value={testEmail}
              onChange={(event) => setTestEmail(event.target.value)}
              placeholder="voce@exemplo.com"
            />
          </label>
          <button className="btn btn-primary" type="submit" disabled={isSendingTest || testEmail.trim() === ""}>
            {isSendingTest ? "Enviando..." : "Enviar teste"}
          </button>
        </form>
        {testError && <p className="error">{testError}</p>}
        {testMessage && <p className="muted">{testMessage}</p>}
      </article>
    </section>
  );
}
