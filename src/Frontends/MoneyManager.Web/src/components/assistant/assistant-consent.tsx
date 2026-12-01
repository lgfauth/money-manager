"use client";

import Link from "next/link";
import { ShieldCheck } from "lucide-react";
import { Button } from "@/components/ui/button";
import { LEGAL_PRIVACY_POLICY_URL } from "@/config/legal";

interface AssistantConsentProps {
  version: string;
  isSubmitting: boolean;
  onAccept: () => void;
}

/** Consentimento LGPD do assistente, pedido no primeiro uso e a cada nova versão do texto. */
export function AssistantConsent({ version, isSubmitting, onAccept }: AssistantConsentProps) {
  return (
    <div className="space-y-4 p-4 text-sm">
      <div className="flex items-center gap-2 font-medium">
        <ShieldCheck className="size-5 text-primary" aria-hidden />
        Antes de começar
      </div>
      <div className="space-y-3 text-muted-foreground">
        <p>
          Para responder, o assistente envia a sua pergunta e os dados financeiros necessários para
          respondê-la (por exemplo, valores, datas, descrições e categorias de lançamentos, saldos e
          faturas) a um provedor de inteligência artificial, a Anthropic. Esses dados são usados
          apenas para gerar a resposta.
        </p>
        <p>
          As conversas ficam guardadas na sua conta para você consultar depois e são apagadas se
          você excluir a conta.
        </p>
        <p>
          O assistente pode errar. Confira valores importantes antes de tomar decisões.
        </p>
        <p>
          Saiba mais na{" "}
          <Link
            href={LEGAL_PRIVACY_POLICY_URL}
            target="_blank"
            rel="noopener noreferrer"
            className="font-medium text-primary underline underline-offset-4"
          >
            Política de Privacidade
          </Link>
          .
        </p>
      </div>
      <Button className="w-full" disabled={isSubmitting} onClick={onAccept}>
        {isSubmitting ? "Registrando..." : "Aceitar e usar o assistente"}
      </Button>
      <p className="text-center text-xs text-muted-foreground">Versão do termo: {version}</p>
    </div>
  );
}
