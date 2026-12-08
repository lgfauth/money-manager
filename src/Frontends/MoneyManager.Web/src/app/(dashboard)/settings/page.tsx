"use client";

import { useEffect } from "react";
import { useTheme } from "next-themes";
import { Palette, DollarSign, Mail } from "lucide-react";

import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { Switch } from "@/components/ui/switch";
import { Card, CardContent, CardHeader, CardTitle } from "@/components/ui/card";
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from "@/components/ui/select";
import { MoneyInput } from "@/components/shared/money-input";
import { ColorPicker } from "@/components/shared/color-picker";
import { PageHeader } from "@/components/shared/page-header";
import { CardGridSkeleton } from "@/components/shared/loading-skeleton";
import {
  useSettings,
  useUpdateInactivityReminders,
  useUpdateSettings,
} from "@/hooks/use-settings";
import { useSettingsStore } from "@/stores/settings-store";
import { currencies } from "@/config/currencies";

const DATE_FORMATS = [
  { value: "dd/MM/yyyy", label: "dd/MM/yyyy" },
  { value: "MM/dd/yyyy", label: "MM/dd/yyyy" },
  { value: "yyyy-MM-dd", label: "yyyy-MM-dd" },
];

const THEMES = [
  { value: "light", label: "Claro" },
  { value: "dark", label: "Escuro" },
  { value: "system", label: "Automático" },
];

export default function SettingsPage() {
  const { data: settings, isLoading } = useSettings();
  const update = useUpdateSettings();
  const updateReminders = useUpdateInactivityReminders();
  const { setTheme } = useTheme();
  const setStoreCurrency = useSettingsStore((s) => s.setCurrency);

  // Sync theme from API to next-themes
  useEffect(() => {
    if (settings?.theme) {
      setTheme(settings.theme);
    }
  }, [settings?.theme, setTheme]);

  const handleUpdate = (partial: Record<string, unknown>) => {
    if (!settings) return;
    update.mutate({ ...settings, ...partial });
  };

  if (isLoading) {
    return (
      <div className="space-y-6">
        <PageHeader title="Configurações" description="Personalize sua experiência" />
        <CardGridSkeleton count={3} />
      </div>
    );
  }

  if (!settings) return null;

  return (
    <div className="space-y-6">
      <PageHeader
        title="Configurações"
        description="Personalize sua experiência"
      />

      {/* Financial preferences */}
      <Card>
        <CardHeader>
          <CardTitle className="text-base flex items-center gap-2">
            <DollarSign className="h-4 w-4" />
            Preferências Financeiras
          </CardTitle>
        </CardHeader>
        <CardContent className="space-y-4">
          <div className="grid gap-4 sm:grid-cols-2">
            <div className="space-y-2">
              <Label>Moeda</Label>
              <Select
                value={settings.currency}
                onValueChange={(v) => {
                  if (!v) return;
                  handleUpdate({ currency: v });
                  setStoreCurrency(v);
                }}
              >
                <SelectTrigger className="w-full">
                  <SelectValue />
                </SelectTrigger>
                <SelectContent>
                  {currencies.map((c) => (
                    <SelectItem key={c.code} value={c.code}>
                      {c.code} — {c.name}
                    </SelectItem>
                  ))}
                </SelectContent>
              </Select>
            </div>

            <div className="space-y-2">
              <Label>Formato de Data</Label>
              <Select
                value={settings.dateFormat}
                onValueChange={(v) => v && handleUpdate({ dateFormat: v })}
              >
                <SelectTrigger className="w-full">
                  <SelectValue />
                </SelectTrigger>
                <SelectContent>
                  {DATE_FORMATS.map((f) => (
                    <SelectItem key={f.value} value={f.value}>
                      {f.label}
                    </SelectItem>
                  ))}
                </SelectContent>
              </Select>
            </div>

            <div className="space-y-2">
              <Label>Dia do Fechamento do Mês</Label>
              <Input
                type="number"
                min={1}
                max={28}
                value={settings.monthClosingDay}
                onChange={(e) =>
                  handleUpdate({
                    monthClosingDay: Math.min(
                      28,
                      Math.max(1, parseInt(e.target.value) || 1)
                    ),
                  })
                }
              />
            </div>

            <div className="space-y-2">
              <Label>Orçamento Padrão</Label>
              <MoneyInput
                value={settings.defaultBudget ?? 0}
                onChange={(v) => handleUpdate({ defaultBudget: v })}
                currencyCode={settings.currency}
              />
            </div>
          </div>
        </CardContent>
      </Card>

      {/* Appearance */}
      <Card>
        <CardHeader>
          <CardTitle className="text-base flex items-center gap-2">
            <Palette className="h-4 w-4" />
            Aparência
          </CardTitle>
        </CardHeader>
        <CardContent className="space-y-4">
          <div className="space-y-2">
            <Label>Tema</Label>
            <div className="flex gap-2">
              {THEMES.map((t) => (
                <Button
                  key={t.value}
                  variant={settings.theme === t.value ? "default" : "outline"}
                  size="sm"
                  onClick={() => {
                    handleUpdate({ theme: t.value });
                    setTheme(t.value);
                  }}
                >
                  {t.label}
                </Button>
              ))}
            </div>
          </div>

          <div className="space-y-2">
            <Label>Cor de Destaque</Label>
            <ColorPicker
              value={settings.primaryColor}
              onChange={(v) => handleUpdate({ primaryColor: v })}
            />
          </div>
        </CardContent>
      </Card>

      {/* E-mails */}
      <Card>
        <CardHeader>
          <CardTitle className="text-base flex items-center gap-2">
            <Mail className="h-4 w-4" />
            E-mails
          </CardTitle>
        </CardHeader>
        <CardContent className="space-y-4">
          <div className="flex items-start justify-between gap-4">
            <div className="space-y-1">
              <Label htmlFor="inactivity-reminders">
                Lembretes quando eu ficar um tempo sem acessar
              </Label>
              <p className="text-sm text-muted-foreground">
                Enviamos um lembrete depois de 45 dias sem acesso. O aviso de que a conta
                pode ser excluída por inatividade é enviado sempre, mesmo com os lembretes
                desligados.
              </p>
            </div>
            <Switch
              id="inactivity-reminders"
              checked={!settings.inactivityRemindersDisabledAt}
              disabled={updateReminders.isPending}
              onCheckedChange={(enabled) => updateReminders.mutate(enabled)}
            />
          </div>
        </CardContent>
      </Card>
    </div>
  );
}
