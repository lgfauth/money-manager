"use client";

import { usePathname, useRouter } from "next/navigation";
import {
  Menu,
  LogOut,
  User,
  Settings,
  MessageSquarePlus,
  Eye,
  EyeOff,
  Star,
} from "lucide-react";
import { Button } from "@/components/ui/button";
import { Avatar, AvatarFallback, AvatarImage } from "@/components/ui/avatar";
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuGroup,
  DropdownMenuItem,
  DropdownMenuLabel,
  DropdownMenuSeparator,
  DropdownMenuTrigger,
} from "@/components/ui/dropdown-menu";
import { useProfile } from "@/hooks/use-profile";
import {
  getProfileImageSrc,
  getUserDisplayName,
  getUserInitials,
} from "@/lib/user-display";
import { useAuthStore } from "@/stores/auth-store";
import { useMoneyPrivacyStore } from "@/stores/money-privacy-store";
import { useUIStore } from "@/stores/ui-store";
import { useLogout } from "@/hooks/use-auth";
import { useIsPremium } from "@/hooks/use-subscription";
import {
  Tooltip,
  TooltipContent,
  TooltipProvider,
  TooltipTrigger,
} from "@/components/ui/tooltip";
import { InvoiceImportIndicator } from "@/components/invoice-imports/invoice-import-indicator";
import { StatementImportIndicator } from "@/components/statement-imports/statement-import-indicator";
import { Breadcrumb } from "./breadcrumb";

export function Header() {
  const { user } = useAuthStore();
  const { data: profile } = useProfile();
  const { toggleSidebar } = useUIStore();
  const { hideMoneyValues, toggleMoneyVisibility } = useMoneyPrivacyStore();
  const handleLogout = useLogout();
  const pathname = usePathname();
  const router = useRouter();
  const isPremium = useIsPremium();

  const displayName = getUserDisplayName(
    profile?.fullName || profile?.name || user?.name,
    profile?.email || user?.email
  );
  const displayEmail = profile?.email || user?.email || "";
  const initials = getUserInitials(displayName, displayEmail);
  const profileImageSrc = getProfileImageSrc(profile?.profilePicture);

  return (
    <header className="sticky top-0 z-30 flex h-14 items-center gap-4 border-b bg-card/80 px-4 backdrop-blur-sm md:px-6">
      {/* Mobile menu toggle */}
      <Button
        variant="ghost"
        size="icon"
        className="md:hidden"
        onClick={toggleSidebar}
      >
        <Menu className="h-5 w-5" />
        <span className="sr-only">Menu</span>
      </Button>

      {/* Breadcrumb */}
      <div className="min-w-0 flex-1 overflow-hidden">
        <Breadcrumb pathname={pathname} />
      </div>

      <div className="flex items-center gap-1">
        <InvoiceImportIndicator />
        <StatementImportIndicator />
        <Button
          variant="ghost"
          size="icon"
          onClick={toggleMoneyVisibility}
          aria-label={hideMoneyValues ? "Mostrar valores" : "Ocultar valores"}
          title={hideMoneyValues ? "Mostrar valores" : "Ocultar valores"}
        >
          {hideMoneyValues ? (
            <EyeOff className="h-5 w-5" />
          ) : (
            <Eye className="h-5 w-5" />
          )}
          <span className="sr-only">
            {hideMoneyValues ? "Mostrar valores" : "Ocultar valores"}
          </span>
        </Button>

        <TooltipProvider>
          <Tooltip>
            <TooltipTrigger render={<Button variant="ghost" size="icon" aria-label="Status premium" />}>
              <span className="inline-flex h-5 w-5 items-center justify-center rounded-full border border-amber-400">
                <Star
                  className={`h-3.5 w-3.5 text-amber-400 ${
                    isPremium ? "fill-slate-300" : "fill-transparent"
                  }`}
                />
              </span>
            </TooltipTrigger>
            <TooltipContent>
              {isPremium ? "Premium ativo" : "Inativo"}
            </TooltipContent>
          </Tooltip>
        </TooltipProvider>
      </div>

      {/* User menu */}
      <DropdownMenu>
        <DropdownMenuTrigger className="rounded-full outline-none focus-visible:ring-2 focus-visible:ring-ring">
          <Avatar className="h-9 w-9 ring-2 ring-primary/30">
            {profileImageSrc && (
              <AvatarImage
                src={profileImageSrc}
                alt={`Foto de ${displayName}`}
              />
            )}
            <AvatarFallback className="bg-primary text-white text-xs font-semibold">
              {initials}
            </AvatarFallback>
          </Avatar>
        </DropdownMenuTrigger>
        <DropdownMenuContent align="end" className="w-56">
          <DropdownMenuGroup>
            <DropdownMenuLabel>
              <div className="flex flex-col space-y-1">
                <p className="text-sm font-medium">{displayName}</p>
                <p className="text-xs text-muted-foreground">{displayEmail}</p>
              </div>
            </DropdownMenuLabel>
          </DropdownMenuGroup>
          <DropdownMenuSeparator />
          <DropdownMenuGroup>
            <DropdownMenuItem onClick={() => router.push("/profile")}>
              <User className="mr-2 h-4 w-4" />
              Perfil
            </DropdownMenuItem>
            <DropdownMenuItem onClick={() => router.push("/settings")}>
              <Settings className="mr-2 h-4 w-4" />
              Configurações
            </DropdownMenuItem>
            <DropdownMenuItem onClick={() => router.push("/report")}>
              <MessageSquarePlus className="mr-2 h-4 w-4" />
              Enviar Report
            </DropdownMenuItem>
          </DropdownMenuGroup>
          <DropdownMenuSeparator />
          <DropdownMenuGroup>
            <DropdownMenuItem onClick={handleLogout}>
              <LogOut className="mr-2 h-4 w-4" />
              Sair
            </DropdownMenuItem>
          </DropdownMenuGroup>
        </DropdownMenuContent>
      </DropdownMenu>
    </header>
  );
}
