export interface UserSettingsDto {
  currency: string;
  dateFormat: string;
  monthClosingDay: number;
  defaultBudget?: number;
  theme: string;
  primaryColor: string;
  /** Desde quando os lembretes de ausência por e-mail estão desativados; vazio = ativos. */
  inactivityRemindersDisabledAt?: string | null;
}

/** Resposta de `PUT /api/settings/inactivity-reminders`. */
export interface InactivityRemindersDto {
  enabled: boolean;
  disabledAt: string | null;
}

/** Corpo de `POST /api/email-preferences/inactivity-reminders/opt-out` (link do e-mail, sem login). */
export interface InactivityReminderOptOutRequestDto {
  token: string;
}
