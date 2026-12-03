"use client";

import { useEffect, useSyncExternalStore } from "react";
import { useForm, useWatch } from "react-hook-form";
import { zodResolver } from "@hookform/resolvers/zod";

import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from "@/components/ui/select";
import {
  Sheet,
  SheetContent,
  SheetDescription,
  SheetFooter,
  SheetHeader,
  SheetTitle,
} from "@/components/ui/sheet";
import { MoneyInput } from "@/components/shared/money-input";
import { useCategories } from "@/hooks/use-categories";
import { cn } from "@/lib/utils";
import { statementImportItemSchema, type StatementImportItemFormData } from "@/lib/validators";
import {
  MAX_DESCRIPTION_LENGTH,
  itemWarningTexts,
  type StatementReviewItemState,
} from "@/lib/statement-import";
import { CategoryType } from "@/types/category";
import type {
  StatementImportItemResponseDto,
  StatementImportItemType,
  StatementImportWarningCode,
} from "@/types/statement-import";

// No celular a edição abre de baixo para cima; no desktop, pela lateral
const MOBILE_QUERY = "(max-width: 767px)";
function useIsMobile() {
  return useSyncExternalStore(
    (onChange) => {
      const media = window.matchMedia(MOBILE_QUERY);
      media.addEventListener("change", onChange);
      return () => media.removeEventListener("change", onChange);
    },
    () => window.matchMedia(MOBILE_QUERY).matches,
    () => false
  );
}

const NO_CATEGORY = "__none__";

const TYPE_OPTIONS: { value: StatementImportItemType; label: string; hint: string }[] = [
  { value: "Income", label: "Receita", hint: "Entrada (crédito)" },
  { value: "Expense", label: "Despesa", hint: "Saída (débito)" },
];

interface StatementImportItemEditorProps {
  item: StatementImportItemResponseDto | null;
  state: StatementReviewItemState | null;
  warnings: StatementImportWarningCode[];
  onOpenChange: (open: boolean) => void;
  onSave: (itemId: string, changes: Partial<StatementReviewItemState>) => void;
}

function toFormValues(state: StatementReviewItemState): StatementImportItemFormData {
  return {
    date: state.date,
    description: state.description,
    amount: state.amount,
    type: state.type,
    categoryId: state.categoryId,
  };
}

/** Edição de um lançamento do extrato: data, descrição, valor, receita/despesa e categoria. */
export function StatementImportItemEditor({
  item,
  state,
  warnings,
  onOpenChange,
  onSave,
}: StatementImportItemEditorProps) {
  const isMobile = useIsMobile();
  const { data: categories } = useCategories();

  const {
    register,
    handleSubmit,
    setValue,
    control,
    reset,
    formState: { errors },
  } = useForm<StatementImportItemFormData>({
    resolver: zodResolver(statementImportItemSchema),
    defaultValues: state ? toFormValues(state) : undefined,
  });

  useEffect(() => {
    if (state) reset(toFormValues(state));
  }, [state, reset]);

  const amount = useWatch({ control, name: "amount" });
  const type = useWatch({ control, name: "type" });
  const categoryId = useWatch({ control, name: "categoryId" });

  // A categoria precisa ser do tipo do lançamento (o servidor recusa a de outro tipo)
  const categoryType = type === "Income" ? CategoryType.Income : CategoryType.Expense;
  const typeCategories = categories?.filter((c) => c.type === categoryType);

  const changeType = (next: StatementImportItemType) => {
    if (next === type) return;
    setValue("type", next, { shouldValidate: true });
    const nextCategoryType = next === "Income" ? CategoryType.Income : CategoryType.Expense;
    const current = categories?.find((c) => c.id === categoryId);
    if (current && current.type !== nextCategoryType) setValue("categoryId", null);
  };

  const submit = (data: StatementImportItemFormData) => {
    if (!item) return;
    onSave(item.id, {
      date: data.date,
      description: data.description.trim(),
      amount: data.amount,
      type: data.type,
      categoryId: data.categoryId,
    });
    onOpenChange(false);
  };

  return (
    <Sheet open={!!item} onOpenChange={onOpenChange}>
      <SheetContent
        side={isMobile ? "bottom" : "right"}
        className="max-h-[90dvh] overflow-y-auto"
      >
        <SheetHeader>
          <SheetTitle>Editar lançamento</SheetTitle>
          <SheetDescription>As alterações valem só para esta importação.</SheetDescription>
        </SheetHeader>

        {item && (
          <form
            id="statement-import-item-form"
            onSubmit={handleSubmit(submit)}
            className="space-y-4 px-4"
          >
            {warnings.length > 0 && (
              <ul className="space-y-1 rounded-lg bg-muted/60 p-3 text-xs">
                {warnings.map((code) => (
                  <li key={code}>
                    <span className="font-medium">{itemWarningTexts[code]?.label ?? code}:</span>{" "}
                    {itemWarningTexts[code]?.help}
                  </li>
                ))}
              </ul>
            )}

            <div className="space-y-2">
              <Label id="statement-item-type-label">Tipo</Label>
              <div
                role="radiogroup"
                aria-labelledby="statement-item-type-label"
                className="grid grid-cols-2 gap-2"
              >
                {TYPE_OPTIONS.map((option) => {
                  const selected = type === option.value;
                  return (
                    <button
                      key={option.value}
                      type="button"
                      role="radio"
                      aria-checked={selected}
                      onClick={() => changeType(option.value)}
                      className={cn(
                        "rounded-lg border p-2 text-left text-sm transition-colors",
                        "focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring",
                        selected
                          ? option.value === "Income"
                            ? "border-income bg-income/10"
                            : "border-expense bg-expense/10"
                          : "hover:bg-muted/50"
                      )}
                    >
                      <span className="block font-medium">{option.label}</span>
                      <span className="block text-xs text-muted-foreground">{option.hint}</span>
                    </button>
                  );
                })}
              </div>
            </div>

            <div className="space-y-2">
              <Label htmlFor="statement-item-date">Data</Label>
              <Input id="statement-item-date" type="date" {...register("date")} />
              {errors.date && <p className="text-xs text-destructive">{errors.date.message}</p>}
            </div>

            <div className="space-y-2">
              <Label htmlFor="statement-item-description">Descrição</Label>
              <Input
                id="statement-item-description"
                maxLength={MAX_DESCRIPTION_LENGTH}
                {...register("description")}
              />
              {errors.description && (
                <p className="text-xs text-destructive">{errors.description.message}</p>
              )}
            </div>

            <div className="space-y-2">
              <Label htmlFor="statement-item-amount">Valor</Label>
              <MoneyInput
                id="statement-item-amount"
                value={amount ?? 0}
                onChange={(v) => setValue("amount", v, { shouldValidate: true })}
              />
              {errors.amount && <p className="text-xs text-destructive">{errors.amount.message}</p>}
            </div>

            <div className="space-y-2">
              <Label>Categoria</Label>
              <Select
                value={categoryId ?? NO_CATEGORY}
                onValueChange={(v) =>
                  setValue("categoryId", !v || v === NO_CATEGORY ? null : (v as string))
                }
              >
                <SelectTrigger className="w-full">
                  <SelectValue>
                    {(value: string) => {
                      const cat = typeCategories?.find((c) => c.id === value);
                      if (!cat) return "Sem categoria";
                      return (
                        <span className="flex items-center gap-2">
                          <span
                            className="h-2 w-2 rounded-full"
                            style={{ backgroundColor: cat.color }}
                          />
                          {cat.name}
                        </span>
                      );
                    }}
                  </SelectValue>
                </SelectTrigger>
                <SelectContent>
                  <SelectItem value={NO_CATEGORY}>Sem categoria</SelectItem>
                  {typeCategories?.map((cat) => (
                    <SelectItem key={cat.id} value={cat.id}>
                      <span className="flex items-center gap-2">
                        <span
                          className="h-2 w-2 rounded-full"
                          style={{ backgroundColor: cat.color }}
                        />
                        {cat.name}
                      </span>
                    </SelectItem>
                  ))}
                </SelectContent>
              </Select>
              <p className="text-xs text-muted-foreground">
                {type === "Income" ? "Categorias de receita." : "Categorias de despesa."}
                {item.categoryHint && !categoryId && ` Sugestão da leitura: ${item.categoryHint}.`}
              </p>
            </div>
          </form>
        )}

        <SheetFooter className="flex-row justify-end gap-2">
          <Button type="button" variant="outline" onClick={() => onOpenChange(false)}>
            Cancelar
          </Button>
          <Button type="submit" form="statement-import-item-form">
            Salvar
          </Button>
        </SheetFooter>
      </SheetContent>
    </Sheet>
  );
}
