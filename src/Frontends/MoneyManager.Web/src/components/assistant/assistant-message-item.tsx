"use client";

import ReactMarkdown from "react-markdown";
import { AlertCircle, Check, Loader2, X } from "lucide-react";
import type { AssistantChatMessage } from "@/types/assistant";
import { AssistantActionCard } from "./assistant-action-card";
import { AssistantBatchActionCard } from "./assistant-batch-action-card";
import { AssistantFeedback } from "./assistant-feedback";
import { AssistantTable } from "./assistant-table";

interface AssistantMessageItemProps {
  message: AssistantChatMessage;
  onNavigate?: () => void;
}

export function AssistantMessageItem({ message, onNavigate }: AssistantMessageItemProps) {
  if (message.role === "user") {
    return (
      <div className="flex justify-end">
        <p className="max-w-[85%] whitespace-pre-wrap break-words rounded-2xl rounded-br-sm bg-primary px-3 py-2 text-sm text-primary-foreground">
          {message.text}
        </p>
      </div>
    );
  }

  const isWaiting = message.status === "streaming" && message.text.length === 0 && message.tools.every((tool) => !tool.isRunning);

  return (
    <div className="space-y-2">
      {message.tools.length > 0 && (
        <ul className="space-y-1" aria-live="polite">
          {message.tools.map((tool) => (
            <li key={tool.toolUseId} className="flex items-center gap-1.5 text-xs text-muted-foreground">
              {tool.isRunning ? (
                <Loader2 className="size-3 animate-spin" aria-hidden />
              ) : tool.isSuccess ? (
                <Check className="size-3 text-emerald-600" aria-hidden />
              ) : (
                <X className="size-3 text-amber-600" aria-hidden />
              )}
              <span>{tool.label}</span>
            </li>
          ))}
        </ul>
      )}

      {isWaiting && (
        <p className="flex items-center gap-1.5 text-xs text-muted-foreground">
          <Loader2 className="size-3 animate-spin" aria-hidden />
          Pensando...
        </p>
      )}

      {message.text && (
        <div className="prose prose-sm dark:prose-invert max-w-none break-words prose-p:my-1.5 prose-ul:my-1.5 prose-ol:my-1.5">
          <ReactMarkdown>{message.text}</ReactMarkdown>
        </div>
      )}

      {message.displayBlocks.map((block, index) => (
        <AssistantTable key={`${block.toolName}-${index}`} block={block} onNavigate={onNavigate} />
      ))}

      {message.actions.map((action) =>
        action.type === "RecategorizeBatch" ? (
          <AssistantBatchActionCard key={action.id} action={action} />
        ) : (
          <AssistantActionCard key={action.id} action={action} />
        )
      )}

      {message.status === "error" && message.errorMessage && (
        <p role="alert" className="flex items-start gap-1.5 rounded-lg border border-destructive/30 bg-destructive/10 px-3 py-2 text-xs text-destructive">
          <AlertCircle className="mt-0.5 size-3.5 shrink-0" aria-hidden />
          <span>{message.errorMessage}</span>
        </p>
      )}

      {message.messageId && message.status !== "streaming" && (
        <AssistantFeedback messageId={message.messageId} feedback={message.feedback} />
      )}
    </div>
  );
}
