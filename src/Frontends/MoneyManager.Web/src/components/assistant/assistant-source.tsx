"use client";

import Link from "next/link";
import { ArrowUpRight } from "lucide-react";
import { buildSourceHref, formatSourceLabel } from "@/lib/assistant-display";
import type { AssistantDisplaySourceDto } from "@/types/assistant";

interface AssistantSourceProps {
  source: AssistantDisplaySourceDto;
  onNavigate?: () => void;
}

/** "Baseado em N transações de outubro", com link para /transactions quando os filtros cabem na URL. */
export function AssistantSource({ source, onNavigate }: AssistantSourceProps) {
  const label = formatSourceLabel(source);
  const href = buildSourceHref(source);

  if (!href) {
    return <p className="text-xs text-muted-foreground">{label}</p>;
  }

  return (
    <Link
      href={href}
      onClick={onNavigate}
      className="inline-flex items-center gap-1 text-xs text-primary underline-offset-4 hover:underline"
    >
      {label}
      <ArrowUpRight className="size-3" aria-hidden />
    </Link>
  );
}
