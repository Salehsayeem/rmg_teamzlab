"use client";

import {
  useCallback,
  useEffect,
  useId,
  useRef,
  useState,
  useSyncExternalStore,
} from "react";
import { HelpIcon } from "@/components/icons";
import { claimOverlay, isTopmost, releaseOverlay } from "@/lib/dialogKeys";
import type { Dict, Lang } from "@/lib/i18n/getDict";

export const TOUR_STORAGE_KEY = "rmg-tour-done";

// Auto-open state lives in a tiny localStorage-backed store (the ThemeProvider
// pattern): useSyncExternalStore re-reads after hydration, so no effect needs
// to call setState.
const listeners = new Set<() => void>();
function subscribe(listener: () => void) {
  listeners.add(listener);
  return () => {
    listeners.delete(listener);
  };
}
function getSeen(): boolean {
  try {
    return localStorage.getItem(TOUR_STORAGE_KEY) !== null;
  } catch {
    return true; // storage unreadable — never nag; the ? button still reopens
  }
}
function getSeenServer(): boolean {
  return true; // closed on the server; the post-hydration read decides
}
function markSeen() {
  try {
    localStorage.setItem(TOUR_STORAGE_KEY, "done");
  } catch {
    // private mode / storage disabled — the tour still closes
  }
  listeners.forEach((notify) => notify());
}

type StepKey = keyof Dict["tour"]["steps"];

/** Visit order of the wizard's steps; keys index dict.tour.steps. */
const STEP_ORDER: readonly StepKey[] = [
  "welcome",
  "dashboard",
  "buyer",
  "style",
  "approve",
  "bom",
  "capture",
  "confirm",
  "done",
];

/** Steps with a destination get a Go-to link; BOMs live under a style, so /styles serves those steps too. */
const STEP_HREFS: Partial<Record<StepKey, string>> = {
  dashboard: "/dashboard",
  buyer: "/buyers",
  style: "/styles",
  approve: "/styles",
  bom: "/styles",
  capture: "/orders",
  confirm: "/orders",
};

// Local glyph — icons.tsx is outside this module's ownership (see MobileNav).
function CloseIcon() {
  return (
    <svg
      viewBox="0 0 24 24"
      fill="none"
      stroke="currentColor"
      strokeWidth={1.8}
      strokeLinecap="round"
      strokeLinejoin="round"
      className="size-4"
      aria-hidden="true"
    >
      <path d="M18 6 6 18" />
      <path d="m6 6 12 12" />
    </svg>
  );
}

/**
 * First-run guided tour: a step wizard dialog opened by the header help button
 * and auto-opened once per browser (localStorage flag, every close path sets
 * it, so a dismissed tour never nags again). Focus wiring mirrors the BOM
 * confirm dialog; Go-to actions are plain anchors — full navigation like the
 * mobile-nav links.
 */
export function TourModal({ lang, dict }: { lang: Lang; dict: Dict }) {
  const t = dict.tour;
  const total = STEP_ORDER.length;
  const seen = useSyncExternalStore(subscribe, getSeen, getSeenServer);
  // null follows the auto-open; a button press overrides it until the next mount.
  const [manualOpen, setManualOpen] = useState<boolean | null>(null);
  const open = manualOpen ?? !seen;
  const [step, setStep] = useState(0);
  const triggerRef = useRef<HTMLButtonElement>(null);
  const panelRef = useRef<HTMLDivElement>(null);
  // Focus returns to the help button in an effect after the close commit (a
  // direct focus() call in a close handler is dead — see BomForms).
  const restoreFocusRef = useRef(false);
  useEffect(() => {
    if (!open && restoreFocusRef.current) {
      restoreFocusRef.current = false;
      triggerRef.current?.focus();
    }
  }, [open]);

  const close = useCallback(() => {
    // Every close path lands here — finish, skip, Escape, ✕, backdrop or a
    // Go-to navigation — so the tour is marked seen whatever dismissed it.
    markSeen();
    restoreFocusRef.current = true;
    setManualOpen(false);
  }, []);

  // Alertdialog semantics: Escape closes and Tab cycles inside the card; the
  // listener sits on document so it still fires when focus has escaped.
  useEffect(() => {
    if (!open) return;
    const overlay = claimOverlay();
    const onKey = (event: KeyboardEvent) => {
      // Co-open: a newer overlay (drawer, release panel) owns the keys until it closes.
      if (!isTopmost(overlay)) return;
      if (event.key === "Escape") {
        event.preventDefault();
        close();
        return;
      }
      if (event.key !== "Tab") return;
      const panel = panelRef.current;
      if (!panel) return;
      const focusables = panel.querySelectorAll<HTMLElement>(
        "button:not([disabled]), a[href]",
      );
      if (focusables.length === 0) return;
      const first = focusables[0];
      const last = focusables[focusables.length - 1];
      if (!panel.contains(document.activeElement)) {
        // Focus escaped the dialog (e.g. to <body>): pull it back to the
        // edge the Tab was heading toward.
        event.preventDefault();
        (event.shiftKey ? last : first).focus();
        return;
      }
      if (event.shiftKey && document.activeElement === first) {
        event.preventDefault();
        // Held auto-repeat parks at the edge instead of spinning the wrap.
        if (!event.repeat) last.focus();
      } else if (!event.shiftKey && document.activeElement === last) {
        event.preventDefault();
        if (!event.repeat) first.focus();
      }
    };
    document.addEventListener("keydown", onKey);
    return () => {
      document.removeEventListener("keydown", onKey);
      releaseOverlay(overlay);
    };
  }, [open, close]);

  // Scroll lock while the wizard is up (same as the mobile-nav drawer).
  useEffect(() => {
    if (open) {
      document.body.style.overflow = "hidden";
      return () => {
        document.body.style.overflow = "";
      };
    }
  }, [open]);

  const openTour = useCallback(() => {
    setStep(0); // a reopened tour starts over at the welcome step
    setManualOpen(true);
  }, []);

  const titleId = useId();
  const bodyId = useId();
  const current = STEP_ORDER[step];
  const currentStep = t.steps[current];
  const href = STEP_HREFS[current];
  const first = step === 0;
  const last = step === total - 1;

  return (
    <>
      <button
        type="button"
        ref={triggerRef}
        aria-label={t.open}
        title={t.open}
        onClick={openTour}
        className="flex size-10 shrink-0 items-center justify-center rounded-lg border border-border bg-background text-sidebar-foreground transition-colors hover:border-primary hover:bg-accent focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
      >
        <HelpIcon />
      </button>
      {open && (
        <div className="fixed inset-0 z-50 flex items-center justify-center p-4">
          <div aria-hidden="true" onClick={close} className="absolute inset-0 bg-foreground/50" />
          <div
            ref={panelRef}
            role="dialog"
            aria-modal="true"
            aria-labelledby={titleId}
            aria-describedby={bodyId}
            className="relative w-full max-w-lg rounded-lg border border-border bg-card p-6 shadow-lg"
          >
            <div className="flex items-start gap-3">
              <div className="min-w-0 flex-1">
                <p id={titleId} className="text-base font-semibold tracking-tight">{t.title}</p>
                <p aria-live="polite" className="mt-0.5 text-xs text-sidebar-foreground">
                  {t.step.replace("{n}", String(step + 1)).replace("{total}", String(total))}
                </p>
              </div>
              <button
                type="button"
                aria-label={t.close}
                title={t.close}
                onClick={close}
                className="flex size-8 shrink-0 items-center justify-center rounded-lg border border-border text-sidebar-foreground transition-colors hover:border-primary hover:bg-accent focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
              >
                <CloseIcon />
              </button>
            </div>
            <div id={bodyId}>
              <h2 className="mt-4 text-sm font-medium">{currentStep.title}</h2>
              <ul className="mt-2 list-disc space-y-1.5 ps-5 text-sm text-sidebar-foreground">
                {currentStep.bullets.map((bullet) => (
                  <li key={bullet}>{bullet}</li>
                ))}
              </ul>
            </div>
            <div aria-hidden="true" className="mt-5 flex items-center gap-1.5">
              {STEP_ORDER.map((key, index) => (
                <span
                  key={key}
                  className={
                    index === step
                      ? "h-1.5 w-4 rounded-full bg-primary"
                      : "h-1.5 w-1.5 rounded-full bg-border"
                  }
                />
              ))}
            </div>
            <div className="mt-4 flex items-center justify-between gap-2">
              {!last && (
                <button
                  type="button"
                  onClick={close}
                  className="flex h-10 items-center rounded-lg px-3 text-sm font-medium text-sidebar-foreground transition-colors hover:bg-accent focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
                >
                  {t.skip}
                </button>
              )}
              <div className="ms-auto flex items-center gap-2">
                {!first && (
                  <button
                    type="button"
                    onClick={() => setStep(step - 1)}
                    className="flex h-10 items-center rounded-lg border border-border px-4 text-sm font-medium text-sidebar-foreground transition-colors hover:border-primary hover:bg-accent focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
                  >
                    {t.back}
                  </button>
                )}
                {!last && (
                  <button
                    type="button"
                    autoFocus={!href}
                    onClick={() => setStep(step + 1)}
                    className="flex h-10 items-center rounded-lg border border-border px-4 text-sm font-medium text-sidebar-foreground transition-colors hover:border-primary hover:bg-accent focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
                  >
                    {t.next}
                  </button>
                )}
                {href && "cta" in currentStep && (
                  <a
                    href={`/${lang}${href}`}
                    autoFocus
                    onClick={close}
                    className="flex h-10 items-center rounded-lg bg-primary px-4 text-sm font-medium text-primary-foreground transition-colors hover:bg-primary/90 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
                  >
                    {currentStep.cta}
                    <span aria-hidden="true" className="ms-2">→</span>
                  </a>
                )}
                {last && (
                  <button
                    type="button"
                    autoFocus
                    onClick={close}
                    className="flex h-10 items-center rounded-lg bg-primary px-4 text-sm font-medium text-primary-foreground transition-colors hover:bg-primary/90 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
                  >
                    {t.finish}
                  </button>
                )}
              </div>
            </div>
          </div>
        </div>
      )}
    </>
  );
}
