"use client";

import { useState } from "react";
import { useForm } from "react-hook-form";
import { zodResolver } from "@hookform/resolvers/zod";
import { Check, Loader2, MessageSquare, Pencil, Trash2, X } from "lucide-react";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Skeleton } from "@/components/ui/skeleton";
import { ConfirmDialog } from "@/components/shared/confirm-dialog";
import {
  useAssistantConversations,
  useDeleteAssistantConversation,
  useOpenAssistantConversation,
  useRenameAssistantConversation,
} from "@/hooks/use-assistant";
import { formatConversationDate } from "@/lib/assistant-display";
import { cn } from "@/lib/utils";
import { useAssistantStore } from "@/stores/assistant-store";
import {
  assistantConversationTitleSchema,
  type AssistantConversationTitleFormData,
} from "@/lib/validators";
import type { AssistantConversationDto } from "@/types/assistant";

interface AssistantConversationListProps {
  currentConversationId: string | null;
}

/** Conversas anteriores: abrir, renomear e excluir (com confirmação). */
export function AssistantConversationList({ currentConversationId }: AssistantConversationListProps) {
  const conversations = useAssistantConversations(true);
  const openConversation = useOpenAssistantConversation();
  const deleteConversation = useDeleteAssistantConversation();
  const [editingId, setEditingId] = useState<string | null>(null);
  const [deleteTarget, setDeleteTarget] = useState<AssistantConversationDto | null>(null);
  const isSending = useAssistantStore((state) => state.isSending);
  const setView = useAssistantStore((state) => state.setView);

  const items = conversations.data?.pages.flatMap((page) => page.items) ?? [];
  const openingId = openConversation.isPending ? openConversation.variables : null;

  if (conversations.isLoading) {
    return (
      <div className="flex-1 space-y-2 p-4" aria-label="Carregando conversas">
        {Array.from({ length: 4 }).map((_, index) => (
          <Skeleton key={index} className="h-14 w-full" />
        ))}
      </div>
    );
  }

  if (conversations.isError) {
    return (
      <div className="flex flex-1 flex-col items-center justify-center gap-3 p-6 text-center text-sm text-muted-foreground">
        <p>Não foi possível carregar suas conversas.</p>
        <Button variant="outline" size="sm" onClick={() => void conversations.refetch()}>
          Tentar novamente
        </Button>
      </div>
    );
  }

  if (items.length === 0) {
    return (
      <div className="flex flex-1 flex-col items-center justify-center gap-2 p-6 text-center text-sm text-muted-foreground">
        <MessageSquare className="size-6" aria-hidden />
        <p>Você ainda não tem conversas com o assistente.</p>
      </div>
    );
  }

  return (
    <div className="flex-1 overflow-y-auto p-2">
      <ul className="space-y-1">
        {items.map((conversation) => (
          <li key={conversation.id}>
            {editingId === conversation.id ? (
              <RenameForm conversation={conversation} onDone={() => setEditingId(null)} />
            ) : (
              <div
                className={cn(
                  "group flex items-center gap-1 rounded-lg pr-1 transition-colors hover:bg-muted",
                  conversation.id === currentConversationId && "bg-muted"
                )}
              >
                <button
                  type="button"
                  onClick={() => {
                    // A conversa aberta ainda recebe a resposta: voltar a ela não cancela nada
                    if (conversation.id === currentConversationId && isSending) setView("chat");
                    else openConversation.mutate(conversation.id);
                  }}
                  disabled={openConversation.isPending}
                  className="min-w-0 flex-1 px-3 py-2 text-left"
                >
                  <span className="flex items-center gap-1.5">
                    <span className="truncate text-sm font-medium">{conversation.title}</span>
                    {openingId === conversation.id && (
                      <Loader2 className="size-3 shrink-0 animate-spin" aria-label="Abrindo" />
                    )}
                  </span>
                  <span className="block text-xs text-muted-foreground">
                    {formatConversationDate(conversation.lastMessageAt)} ·{" "}
                    {conversation.messageCount === 1 ? "1 mensagem" : `${conversation.messageCount} mensagens`}
                  </span>
                </button>
                <Button
                  variant="ghost"
                  size="icon-sm"
                  aria-label={`Renomear a conversa ${conversation.title}`}
                  title="Renomear"
                  onClick={() => setEditingId(conversation.id)}
                >
                  <Pencil aria-hidden />
                </Button>
                <Button
                  variant="ghost"
                  size="icon-sm"
                  aria-label={`Excluir a conversa ${conversation.title}`}
                  title="Excluir"
                  className="text-muted-foreground hover:text-destructive"
                  onClick={() => setDeleteTarget(conversation)}
                >
                  <Trash2 aria-hidden />
                </Button>
              </div>
            )}
          </li>
        ))}
      </ul>

      {conversations.hasNextPage && (
        <div className="p-2 text-center">
          <Button
            variant="ghost"
            size="sm"
            disabled={conversations.isFetchingNextPage}
            onClick={() => void conversations.fetchNextPage()}
          >
            {conversations.isFetchingNextPage && <Loader2 className="animate-spin" aria-hidden />}
            Carregar mais
          </Button>
        </div>
      )}

      <ConfirmDialog
        open={!!deleteTarget}
        onOpenChange={(open) => !open && setDeleteTarget(null)}
        title="Excluir conversa"
        description={`A conversa "${deleteTarget?.title ?? ""}" sai da sua lista e não pode ser reaberta.`}
        confirmLabel="Excluir"
        variant="destructive"
        onConfirm={() => {
          if (deleteTarget) deleteConversation.mutate(deleteTarget.id);
          setDeleteTarget(null);
        }}
      />
    </div>
  );
}

interface RenameFormProps {
  conversation: AssistantConversationDto;
  onDone: () => void;
}

function RenameForm({ conversation, onDone }: RenameFormProps) {
  const rename = useRenameAssistantConversation();
  const form = useForm<AssistantConversationTitleFormData>({
    resolver: zodResolver(assistantConversationTitleSchema),
    defaultValues: { title: conversation.title },
  });
  const error = form.formState.errors.title?.message;

  const submit = form.handleSubmit(({ title }) => {
    if (title === conversation.title) {
      onDone();
      return;
    }
    rename.mutate({ id: conversation.id, title }, { onSuccess: onDone });
  });

  return (
    <form onSubmit={submit} className="space-y-1 rounded-lg bg-muted p-2">
      <div className="flex items-center gap-1">
        <Input
          {...form.register("title")}
          autoFocus
          maxLength={60}
          aria-label="Título da conversa"
          aria-invalid={!!error}
          onKeyDown={(event) => {
            if (event.key === "Escape") {
              event.preventDefault();
              event.stopPropagation();
              onDone();
            }
          }}
          className="h-8 bg-background"
        />
        <Button type="submit" size="icon-sm" aria-label="Salvar título" disabled={rename.isPending}>
          {rename.isPending ? <Loader2 className="animate-spin" aria-hidden /> : <Check aria-hidden />}
        </Button>
        <Button type="button" variant="ghost" size="icon-sm" aria-label="Cancelar" onClick={onDone}>
          <X aria-hidden />
        </Button>
      </div>
      {error && <p className="px-1 text-xs text-destructive">{error}</p>}
    </form>
  );
}
