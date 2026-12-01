"use client";

import { useState } from "react";
import { useForm, useWatch } from "react-hook-form";
import { zodResolver } from "@hookform/resolvers/zod";
import { ThumbsDown, ThumbsUp } from "lucide-react";
import { Button } from "@/components/ui/button";
import { Textarea } from "@/components/ui/textarea";
import { useAssistantFeedback } from "@/hooks/use-assistant";
import { ASSISTANT_FEEDBACK_REASONS } from "@/lib/assistant-display";
import { cn } from "@/lib/utils";
import { assistantFeedbackSchema, type AssistantFeedbackFormData } from "@/lib/validators";
import type { AssistantFeedbackDto } from "@/types/assistant";

const MAX_COMMENT_LENGTH = 500;

interface AssistantFeedbackProps {
  messageId: string;
  feedback: AssistantFeedbackDto | null | undefined;
}

/**
 * Avaliação de uma resposta. O 👎 é gravado no clique e abre os motivos rápidos e o comentário,
 * ambos opcionais. A avaliação pode ser trocada a qualquer momento.
 */
export function AssistantFeedback({ messageId, feedback }: AssistantFeedbackProps) {
  const mutation = useAssistantFeedback();
  const [isDetailOpen, setDetailOpen] = useState(false);
  const rating = feedback?.rating;

  const form = useForm<AssistantFeedbackFormData>({
    resolver: zodResolver(assistantFeedbackSchema),
    defaultValues: { reason: feedback?.reason ?? null, comment: feedback?.comment ?? "" },
  });
  const selectedReason = useWatch({ control: form.control, name: "reason" });
  const comment = useWatch({ control: form.control, name: "comment" }) ?? "";
  const commentError = form.formState.errors.comment?.message;

  const rateUp = () => {
    setDetailOpen(false);
    if (rating !== "up") mutation.mutate({ messageId, rating: "up" });
  };

  const rateDown = () => {
    if (rating !== "down") {
      mutation.mutate({ messageId, rating: "down" });
      form.reset({ reason: null, comment: "" });
    } else {
      form.reset({ reason: feedback?.reason ?? null, comment: feedback?.comment ?? "" });
    }
    setDetailOpen(true);
  };

  const submitDetail = form.handleSubmit((values) => {
    mutation.mutate(
      {
        messageId,
        rating: "down",
        reason: values.reason,
        comment: values.comment ? values.comment : null,
      },
      { onSuccess: () => setDetailOpen(false) }
    );
  });

  return (
    <div className="space-y-2">
      <div className="flex items-center gap-1">
        <Button
          type="button"
          variant="ghost"
          size="icon-xs"
          aria-label="Resposta útil"
          aria-pressed={rating === "up"}
          title="Resposta útil"
          disabled={mutation.isPending}
          onClick={rateUp}
          className={cn(rating === "up" && "bg-emerald-500/15 text-emerald-700 dark:text-emerald-400")}
        >
          <ThumbsUp className={cn(rating === "up" && "fill-current")} aria-hidden />
        </Button>
        <Button
          type="button"
          variant="ghost"
          size="icon-xs"
          aria-label="Resposta não ajudou"
          aria-pressed={rating === "down"}
          aria-expanded={isDetailOpen}
          title="Resposta não ajudou"
          disabled={mutation.isPending}
          onClick={rateDown}
          className={cn(rating === "down" && "bg-destructive/10 text-destructive")}
        >
          <ThumbsDown className={cn(rating === "down" && "fill-current")} aria-hidden />
        </Button>
        {rating && !isDetailOpen && (
          <span className="text-[11px] text-muted-foreground">Obrigado pela avaliação</span>
        )}
      </div>

      {isDetailOpen && (
        <form onSubmit={submitDetail} className="space-y-2 rounded-lg border bg-muted/40 p-3">
          <p className="text-xs font-medium">O que não ficou bom? (opcional)</p>
          <div className="flex flex-wrap gap-1.5" role="group" aria-label="Motivo">
            {ASSISTANT_FEEDBACK_REASONS.map((reason) => {
              const isSelected = selectedReason === reason.value;
              return (
                <button
                  key={reason.value}
                  type="button"
                  aria-pressed={isSelected}
                  onClick={() =>
                    form.setValue("reason", isSelected ? null : reason.value, { shouldDirty: true })
                  }
                  className={cn(
                    "rounded-full border px-2.5 py-1 text-xs transition-colors",
                    isSelected ? "border-primary bg-primary text-primary-foreground" : "hover:bg-muted"
                  )}
                >
                  {reason.label}
                </button>
              );
            })}
          </div>
          <Textarea
            {...form.register("comment")}
            placeholder="Conte o que esperava (opcional)"
            aria-label="Comentário sobre a resposta"
            aria-invalid={!!commentError}
            maxLength={MAX_COMMENT_LENGTH}
            rows={2}
            className="min-h-14 resize-none bg-background text-xs"
          />
          <div className="flex items-center justify-between gap-2">
            <span className={cn("text-[11px] text-muted-foreground", commentError && "text-destructive")}>
              {commentError ?? `${comment.length}/${MAX_COMMENT_LENGTH}`}
            </span>
            <div className="flex gap-1.5">
              <Button type="button" variant="ghost" size="xs" onClick={() => setDetailOpen(false)}>
                Fechar
              </Button>
              <Button type="submit" size="xs" disabled={mutation.isPending}>
                Enviar
              </Button>
            </div>
          </div>
        </form>
      )}
    </div>
  );
}
