"use client";

import Link from "next/link";
import { usePathname } from "next/navigation";

const TABS = [
  { href: "/assistant", label: "Dashboard" },
  { href: "/assistant/conversations", label: "Conversas" },
  { href: "/assistant/settings", label: "Configurações" },
];

// O Dashboard só fica marcado na própria página; as demais abas também nas subpáginas (detalhe)
function isActive(pathname: string, href: string): boolean {
  return href === "/assistant" ? pathname === href : pathname === href || pathname.startsWith(`${href}/`);
}

// Abas da seção Assistente; a do caminho atual fica marcada.
export function AssistantTabs() {
  const pathname = usePathname();

  return (
    <nav className="tabs" aria-label="Seções do assistente">
      {TABS.map((tab) => (
        <Link
          key={tab.href}
          href={tab.href}
          className={`tab ${isActive(pathname, tab.href) ? "tab-active" : ""}`}
          aria-current={isActive(pathname, tab.href) ? "page" : undefined}
        >
          {tab.label}
        </Link>
      ))}
    </nav>
  );
}
