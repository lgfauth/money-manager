"use client";

import { useEffect, useState } from "react";
import Link from "next/link";
import { getEmailTemplates } from "@/lib/admin-api";
import type { EmailTemplateSummaryDto } from "@/types/email-template";

function formatDate(value: string | null): string {
  return value ? new Date(value).toLocaleString("pt-BR") : "—";
}

// "system" é o template padrão criado automaticamente
function formatUpdatedBy(value: string | null): string {
  if (!value) return "—";
  return value === "system" ? "Sistema" : value;
}

export default function EmailTemplatesPage() {
  const [templates, setTemplates] = useState<EmailTemplateSummaryDto[]>([]);
  const [isLoading, setIsLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

  // Carga inicial: o estado só muda depois da resposta (isLoading já começa verdadeiro)
  useEffect(() => {
    let cancelled = false;

    getEmailTemplates()
      .then((loaded) => {
        if (!cancelled) setTemplates(loaded);
      })
      .catch(() => {
        if (!cancelled) setError("Não foi possível carregar os templates de e-mail.");
      })
      .finally(() => {
        if (!cancelled) setIsLoading(false);
      });

    return () => {
      cancelled = true;
    };
  }, []);

  return (
    <section className="stack">
      <article className="card">
        <h2>E-mails</h2>
        <p className="muted">
          Assunto e conteúdo dos e-mails enviados pelo sistema. O cabeçalho e o rodapé são fixos. Qualquer papel consulta
          e pré-visualiza; somente Admin salva e envia teste, com registro na Auditoria.
        </p>
        {error && <p className="error">{error}</p>}
      </article>

      {isLoading && (
        <article className="card">
          <p className="muted">Carregando...</p>
        </article>
      )}

      {!isLoading && !error && (
        <article className="card">
          <div className="table-wrap">
            <table className="audit-table">
              <thead>
                <tr>
                  <th>Tipo</th>
                  <th>Assunto</th>
                  <th>Situação</th>
                  <th>Última alteração</th>
                  <th>Alterado por</th>
                  <th>Ações</th>
                </tr>
              </thead>
              <tbody>
                {templates.map((template) => (
                  <tr key={template.type}>
                    <td>
                      {template.displayName}
                      <br />
                      <span className="code-inline">{template.type}</span>
                    </td>
                    <td>{template.subject}</td>
                    <td>
                      <span className={`status-pill ${template.isDefault ? "" : "success"}`}>
                        {template.isDefault ? "Padrão" : "Editado"}
                      </span>
                    </td>
                    <td>{formatDate(template.updatedAt)}</td>
                    <td>{formatUpdatedBy(template.updatedBy)}</td>
                    <td>
                      <Link href={`/email-templates/${encodeURIComponent(template.type)}`} className="btn">
                        Abrir
                      </Link>
                    </td>
                  </tr>
                ))}

                {templates.length === 0 && (
                  <tr>
                    <td colSpan={6} className="muted">
                      Nenhum template encontrado.
                    </td>
                  </tr>
                )}
              </tbody>
            </table>
          </div>
        </article>
      )}
    </section>
  );
}
