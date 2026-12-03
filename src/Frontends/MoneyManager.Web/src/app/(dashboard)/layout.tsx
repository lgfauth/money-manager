"use client";

import { useCallback, useEffect, useState } from "react";
import { useRouter, usePathname } from "next/navigation";
import { useAuthStore } from "@/stores/auth-store";
import { useAcceptTerms, useProfile, useRefreshProfile } from "@/hooks/use-profile";
import { Sidebar } from "@/components/layout/sidebar";
import { Header } from "@/components/layout/header";
import { MobileNav } from "@/components/layout/mobile-nav";
import { TermsConsentModal } from "@/components/lgpd/terms-consent-modal";
import { WhatsNewModal } from "@/components/layout/whats-new-modal";
import { InvoiceImportWatcher } from "@/components/invoice-imports/invoice-import-watcher";
import { StatementImportWatcher } from "@/components/statement-imports/statement-import-watcher";
import { ReceiptFab } from "@/components/receipts/ReceiptFab";
import { ReceiptConfirmationModal } from "@/components/receipts/ReceiptConfirmationModal";
import { AssistantLauncher } from "@/components/assistant/assistant-launcher";
import type { ReceiptAnalysisResult } from "@/types/receipt";
import { useUnlinkedTargets } from "@/hooks/use-unlinked-targets";
import { removeLegacyPushServiceWorker } from "@/lib/legacy-service-worker-cleanup";
import {
  LEGAL_PRIVACY_POLICY_URL,
  LEGAL_TERMS_OF_USE_URL,
  LEGAL_TERMS_VERSION,
} from "@/config/legal";

export default function DashboardLayout({
  children,
}: {
  children: React.ReactNode;
}) {
  const { isAuthenticated, isHydrated } = useAuthStore();
  const profile = useProfile({ enabled: isHydrated && isAuthenticated });
  const refreshUser = useRefreshProfile();
  const acceptTerms = useAcceptTerms();
  const router = useRouter();
  const pathname = usePathname();
  const [receiptResult, setReceiptResult] = useState<ReceiptAnalysisResult | null>(null);
  const { hasAnyManualTarget } = useUnlinkedTargets();

  // Temporário: remove o service worker de push antigo (especificação 004)
  useEffect(() => {
    removeLegacyPushServiceWorker().catch(() => {
      // Sem impacto no app: o worker antigo só seria removido na próxima visita
    });
  }, []);

  const handleReceiptResult = useCallback((r: ReceiptAnalysisResult) => {
    setReceiptResult(r);
  }, []);

  useEffect(() => {
    if (isHydrated && !isAuthenticated) {
      router.replace(`/login?returnUrl=${encodeURIComponent(pathname)}`);
    }
  }, [isHydrated, isAuthenticated, router, pathname]);

  const requiresTermsAcceptance =
    !!profile.data && !profile.data.termsAccepted;

  const handleAcceptTerms = async () => {
    try {
      await acceptTerms.mutateAsync({ termsVersion: LEGAL_TERMS_VERSION });
      refreshUser();
      await profile.refetch();
    } catch {
      // Feedback is handled in the mutation hook.
    }
  };

  if (!isHydrated || !isAuthenticated || profile.isLoading) {
    return (
      <div className="flex h-screen items-center justify-center">
        <div className="h-8 w-8 animate-spin rounded-full border-4 border-primary border-t-transparent" />
      </div>
    );
  }

  return (
    <div className="flex h-screen">
      <Sidebar />
      <div className="flex flex-1 flex-col overflow-hidden">
        <Header />
        <main className="flex-1 overflow-auto p-4 pb-36 md:p-6 md:pb-6">
          {children}
        </main>
      </div>
      <MobileNav />
      {hasAnyManualTarget && <ReceiptFab onResult={handleReceiptResult} />}
      <ReceiptConfirmationModal
        open={receiptResult !== null}
        result={receiptResult}
        onClose={() => setReceiptResult(null)}
      />
      <TermsConsentModal
        open={requiresTermsAcceptance}
        isSubmitting={acceptTerms.isPending}
        termsVersion={LEGAL_TERMS_VERSION}
        termsOfUseUrl={LEGAL_TERMS_OF_USE_URL}
        privacyPolicyUrl={LEGAL_PRIVACY_POLICY_URL}
        onAccept={handleAcceptTerms}
      />
      <WhatsNewModal />
      <InvoiceImportWatcher />
      <StatementImportWatcher />
      <AssistantLauncher />
    </div>
  );
}
