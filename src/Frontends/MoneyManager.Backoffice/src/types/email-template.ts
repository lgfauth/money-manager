// Espelha os DTOs de /api/admin/email-templates (EmailTemplateRequestDtos e EmailTemplateResponseDtos)

export type EmailType =
  | "EmailConfirmation"
  | "PasswordReset"
  | "PasswordChanged"
  | "EmailChangedNotice"
  | "InactivityReminder"
  | "InactivityFinalNotice"
  | "InactiveAccountDeleted";

// Placeholders vêm sem as chaves (ex.: "link" para {{link}})
export interface EmailTemplateSummaryDto {
  type: EmailType | string;
  displayName: string;
  subject: string;
  isDefault: boolean;
  updatedBy: string | null;
  updatedAt: string | null;
  allowedPlaceholders: string[];
  requiredPlaceholders: string[];
}

export interface EmailTemplateDto extends EmailTemplateSummaryDto {
  markdown: string;
}

export interface EmailTemplateUpdateRequestDto {
  subject: string;
  markdown: string;
}

// HTML completo (com cabeçalho e rodapé fixos) e texto puro, montados com os dados de exemplo
export interface EmailTemplatePreviewDto {
  subject: string;
  html: string;
  text: string;
}

export interface EmailTemplateSendTestResponseDto {
  outboxItemId: string;
}
