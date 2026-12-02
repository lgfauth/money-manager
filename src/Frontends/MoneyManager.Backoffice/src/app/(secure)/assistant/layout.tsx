import { AssistantTabs } from "@/components/assistant/assistant-tabs";

// Seção Assistente: abas comuns; os gráficos (recharts) ficam só na página do Dashboard.
export default function AssistantLayout({ children }: { children: React.ReactNode }) {
  return (
    <div className="stack">
      <AssistantTabs />
      {children}
    </div>
  );
}
