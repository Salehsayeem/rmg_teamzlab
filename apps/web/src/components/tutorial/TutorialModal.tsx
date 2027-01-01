"use client";

import {
  useCallback,
  useEffect,
  useId,
  useRef,
  useState,
  useSyncExternalStore,
  type KeyboardEvent,
} from "react";
import { CAPABILITY_GROUPS, JOURNEY, stepAccess, type StepAccess } from "@/lib/tutorial";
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
    return true; // storage unreadable — never nag; the Tutorial entry still reopens
  }
}
function getSeenServer(): boolean {
  return true; // closed on the server; the post-hydration read decides
}
function markSeen() {
  try {
    localStorage.setItem(TOUR_STORAGE_KEY, "done");
  } catch {
    // private mode / storage disabled — the tutorial still closes
  }
  listeners.forEach((notify) => notify());
}

type View = "journey" | "role";

// Local glyphs, one stroke and weight (icons.tsx has no book, eye or check).
function Glyph({ children }: { children: React.ReactNode }) {
  return (
    <svg
      viewBox="0 0 24 24"
      fill="none"
      stroke="currentColor"
      strokeWidth={1.8}
      strokeLinecap="round"
      strokeLinejoin="round"
      className="size-[18px]"
      aria-hidden="true"
    >
      {children}
    </svg>
  );
}
const BookIcon = () => (
  <Glyph>
    <path d="M12 6.5c-1.6-1.3-3.8-2-6.5-2v13c2.7 0 4.9.7 6.5 2 1.6-1.3 3.8-2 6.5-2v-13c-2.7 0-4.9.7-6.5 2Z" />
    <path d="M12 6.5v13" />
  </Glyph>
);
const CloseIcon = () => (
  <Glyph>
    <path d="M18 6 6 18" />
    <path d="m6 6 12 12" />
  </Glyph>
);
const CheckIcon = () => (
  <Glyph>
    <path d="m5 12.5 4.5 4.5L19 7.5" />
  </Glyph>
);
const EyeIcon = () => (
  <Glyph>
    <path d="M2.5 12S6 5.5 12 5.5 21.5 12 21.5 12 18 18.5 12 18.5 2.5 12 2.5 12Z" />
    <circle cx="12" cy="12" r="2.75" />
  </Glyph>
);
const DashIcon = () => (
  <Glyph>
    <path d="M6 12h12" />
  </Glyph>
);
const ArrowRightIcon = () => (
  <Glyph>
    <path d="M4.5 12h15" />
    <path d="m13.5 6 6 6-6 6" />
  </Glyph>
);

/** What the signed-in role may do with a step — drawn, so the mark never rides on colour alone. */
function AccessMark({ access }: { access: StepAccess }) {
  return (
    <span aria-hidden="true" className="flex shrink-0 items-center">
      {access === "do" ? <CheckIcon /> : access === "view" ? <EyeIcon /> : <DashIcon />}
    </span>
  );
}

const LINK =
  "underline-offset-4 hover:underline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring";

/**
 * Tutorial for people who do not come from garment manufacturing: the app's end-to-end journey
 * in plain words, each step marked with what the signed-in role may do with it, plus a list of
 * everything the role can and cannot do. Reached from the Tutorial entry at the bottom of the
 * sidebar (the drawer on phones) and auto-opened once per browser (localStorage flag, every
 * close path sets it). Focus wiring mirrors the mobile-nav drawer.
 */
export function TutorialModal({
  lang,
  dict,
  perms,
  roles,
}: {
  lang: Lang;
  dict: Dict;
  perms: string[];
  roles: string[];
}) {
  const t = dict.tour;
  // null follows the auto-open; a button press overrides it until the next mount.
  const seen = useSyncExternalStore(subscribe, getSeen, getSeenServer);
  const [manualOpen, setManualOpen] = useState<boolean | null>(null);
  const open = manualOpen ?? !seen;
  const [view, setView] = useState<View>("journey");
  const [index, setIndex] = useState(0);
  const triggerRef = useRef<HTMLButtonElement>(null);
  const panelRef = useRef<HTMLDivElement>(null);
  const stepsRef = useRef<HTMLOListElement>(null);
  // Focus returns to the Tutorial entry in an effect after the close commit (a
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
    // Go-to navigation — so the tutorial is marked seen whatever dismissed it.
    markSeen();
    restoreFocusRef.current = true;
    setManualOpen(false);
  }, []);

  // Alertdialog behaviour: Escape closes and Tab cycles inside the card; the
  // listener sits on document so it still fires when focus has escaped.
  useEffect(() => {
    if (!open) return;
    const overlay = claimOverlay();
    const onKey = (event: globalThis.KeyboardEvent) => {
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

  // Scroll lock while the tutorial is up (same as the mobile-nav drawer).
  useEffect(() => {
    if (open) {
      document.body.style.overflow = "hidden";
      return () => {
        document.body.style.overflow = "";
      };
    }
  }, [open]);

  const openTutorial = useCallback(() => {
    setView("journey"); // a reopened tutorial starts over at the introduction
    setIndex(0);
    setManualOpen(true);
  }, []);

  const titleId = useId();
  const subtitleId = useId();
  const announcementId = useId();
  const step = JOURNEY[index];
  const copy = t.steps[step.id];
  const access = stepAccess(perms, step);
  const accessText =
    access === "do" ? t.access.do : access === "view" ? t.access.view : t.access.none;
  const numbered = JOURNEY.length - 2;
  const last = index === JOURNEY.length - 1;
  const position =
    step.number !== null
      ? t.step.replace("{n}", String(step.number)).replace("{total}", String(numbered))
      : index === 0
        ? t.intro
        : t.wrapUp;

  // Arrow keys walk the step list (down/right forward, up/left back, Home/End to the ends).
  const onStepKeys = (event: KeyboardEvent<HTMLOListElement>) => {
    if (!["ArrowDown", "ArrowUp", "ArrowRight", "ArrowLeft", "Home", "End"].includes(event.key)) return;
    event.preventDefault();
    // From the step that has focus (Tab lands on a step without selecting it), else the selected one.
    const buttons = Array.from(event.currentTarget.querySelectorAll<HTMLButtonElement>("button"));
    const focused = buttons.findIndex((button) => button === document.activeElement);
    const from = focused === -1 ? index : focused;
    const target =
      event.key === "Home"
        ? 0
        : event.key === "End"
          ? JOURNEY.length - 1
          : event.key === "ArrowDown" || event.key === "ArrowRight"
            ? Math.min(from + 1, JOURNEY.length - 1)
            : Math.max(from - 1, 0);
    setIndex(target);
    buttons[target]?.focus();
  };

  return (
    <>
      <button
        type="button"
        ref={triggerRef}
        onClick={openTutorial}
        className="flex h-10 w-full items-center gap-3 rounded-lg px-3 text-sm text-sidebar-foreground transition-colors hover:bg-sidebar-accent hover:text-sidebar-accent-foreground focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
      >
        <span aria-hidden="true" className="shrink-0">
          <BookIcon />
        </span>
        {t.trigger}
      </button>
      {open && (
        <div className="fixed inset-0 z-50 flex items-center justify-center p-3 sm:p-6">
          <div aria-hidden="true" onClick={close} className="absolute inset-0 bg-foreground/50" />
          <div
            ref={panelRef}
            role="dialog"
            aria-modal="true"
            aria-labelledby={titleId}
            aria-describedby={subtitleId}
            className="relative flex max-h-[calc(100dvh-1.5rem)] w-full max-w-4xl flex-col rounded-lg border border-border bg-card shadow-lg sm:max-h-[calc(100dvh-3rem)]"
          >
            <div className="flex items-start gap-3 border-b border-border p-5 pb-4 sm:px-6">
              <div className="min-w-0 flex-1">
                <h2 id={titleId} className="text-lg font-semibold tracking-tight">
                  {t.title}
                </h2>
                <p id={subtitleId} className="mt-1 text-sm text-sidebar-foreground">
                  {t.subtitle}
                </p>
              </div>
              <button
                type="button"
                aria-label={t.close}
                title={t.close}
                onClick={close}
                className="flex size-8 shrink-0 rounded-lg border border-border text-sidebar-foreground transition-colors hover:border-primary hover:bg-accent focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring sm:size-10"
              >
                <CloseIcon />
              </button>
            </div>

            <div
              role="group"
              aria-label={t.views}
              className="flex gap-1 border-b border-border px-5 py-3 sm:px-6"
            >
              {(["journey", "role"] as const).map((option) => (
                <button
                  key={option}
                  type="button"
                  autoFocus={option === "journey"}
                  aria-pressed={view === option}
                  onClick={() => setView(option)}
                  className={
                    view === option
                      ? "h-10 flex-1 rounded-lg bg-primary px-4 text-sm font-medium text-primary-foreground transition-colors focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring sm:flex-none"
                      : "h-10 flex-1 rounded-lg px-4 text-sm font-medium text-sidebar-foreground transition-colors hover:bg-accent hover:text-foreground focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring sm:flex-none"
                  }
                >
                  {option === "journey" ? t.tabs.journey : t.tabs.role}
                </button>
              ))}
            </div>

            {view === "journey" ? (
              // Rows are pinned to the available height: on a short window the list and the detail scroll
                // inside their own columns instead of running under the footer.
                <div className="grid min-h-0 flex-1 grid-cols-1 grid-rows-[auto_minmax(0,1fr)] md:grid-cols-[248px_minmax(0,1fr)] md:grid-rows-1">
                <div className="border-b border-border md:flex md:min-h-0 md:flex-col md:border-b-0 md:border-e">
                  <ol
                    ref={stepsRef}
                    aria-label={t.stepsLabel}
                    onKeyDown={onStepKeys}
                    className="flex gap-1 overflow-x-auto p-3 md:min-h-0 md:flex-1 md:flex-col md:overflow-x-hidden md:overflow-y-auto"
                  >
                    {JOURNEY.map((item, itemIndex) => {
                      const itemAccess = stepAccess(perms, item);
                      return (
                        <li key={item.id} className="shrink-0 md:shrink">
                          <button
                            type="button"
                            onClick={() => setIndex(itemIndex)}
                            aria-current={itemIndex === index ? "step" : undefined}
                            className={
                              itemIndex === index
                                ? "flex min-h-10 min-w-10 items-center justify-center gap-2.5 rounded-lg px-3 py-1.5 text-left text-sm font-medium transition-colors bg-primary text-primary-foreground focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring md:w-full"
                                : "flex min-h-10 min-w-10 items-center justify-center gap-2.5 rounded-lg px-3 py-1.5 text-left text-sm transition-colors text-foreground hover:bg-muted focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring md:w-full"
                            }
                          >
                            <span aria-hidden="true" className="w-[18px] shrink-0 text-center tabular-nums">
                              {item.number ?? <BookIcon />}
                            </span>
                            <span className="sr-only min-w-0 md:not-sr-only md:flex-1">
                              {t.steps[item.id].title}
                            </span>
                            <AccessMark access={itemAccess} />
                            <span className="sr-only">
                              {itemAccess === "do"
                                ? t.access.legendDo
                                : itemAccess === "view"
                                  ? t.access.legendView
                                  : t.access.legendNone}
                            </span>
                          </button>
                        </li>
                      );
                    })}
                  </ol>
                  <p className="mt-auto hidden flex-wrap gap-x-4 gap-y-1 border-t border-border px-4 py-3 text-xs text-sidebar-foreground md:flex">
                    <span className="inline-flex items-center gap-1.5">
                      <CheckIcon />
                      {t.access.legendDo}
                    </span>
                    <span className="inline-flex items-center gap-1.5">
                      <EyeIcon />
                      {t.access.legendView}
                    </span>
                    <span className="inline-flex items-center gap-1.5">
                      <DashIcon />
                      {t.access.legendNone}
                    </span>
                  </p>
                </div>

                <div className="min-h-0 overflow-y-auto p-5 sm:p-6">
                  <p id={announcementId} aria-live="polite" className="sr-only">
                    {position} — {copy.title}
                  </p>
                  <h3 className="text-base font-semibold tracking-tight">{copy.title}</h3>
                  <p className="mt-2 text-sm leading-6">{copy.plain}</p>
                  <h4 className="mt-5 text-sm font-medium">{t.inApp}</h4>
                  <ul className="mt-2 list-disc space-y-1.5 ps-5 text-sm leading-6 text-sidebar-foreground">
                    {copy.bullets.map((bullet) => (
                      <li key={bullet}>{bullet}</li>
                    ))}
                  </ul>
                  {step.number !== null && (
                    <div className="mt-6 flex flex-wrap items-center justify-between gap-3 rounded-lg border border-border p-4">
                      <p className="min-w-0 flex-1 text-sm">
                        <span className="flex items-start gap-2 font-medium">
                          <AccessMark access={access} />
                          {accessText}
                        </span>
                        {"who" in copy && (
                          <span className="mt-1 block ps-[26px] text-sidebar-foreground">
                            {t.doneBy.replace("{who}", copy.who)}
                          </span>
                        )}
                      </p>
                      {step.href && access !== "none" && "cta" in copy && (
                        <a
                          href={`/${lang}${step.href}`}
                          onClick={close}
                          className={
                            access === "do"
                              ? "flex h-10 shrink-0 items-center gap-2 rounded-lg bg-primary px-4 text-sm font-medium text-primary-foreground transition-colors hover:bg-primary/90 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
                              : "flex h-10 shrink-0 items-center gap-2 rounded-lg border border-border px-4 text-sm font-medium text-foreground transition-colors hover:border-primary hover:bg-accent focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
                          }
                        >
                          {copy.cta}
                          <ArrowRightIcon />
                        </a>
                      )}
                    </div>
                  )}
                  {step.id === "done" && (
                    <button
                      type="button"
                      onClick={() => setView("role")}
                      className="mt-6 flex h-10 items-center gap-2 rounded-lg bg-primary px-4 text-sm font-medium text-primary-foreground transition-colors hover:bg-primary/90 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
                    >
                      {t.seeRole}
                      <ArrowRightIcon />
                    </button>
                  )}
                </div>
              </div>
            ) : (
              <div className="min-h-0 overflow-y-auto p-5 sm:p-6">
                <h3 className="text-base font-semibold tracking-tight">
                  {roles.length > 0 ? t.yourRole.replace("{roles}", roles.join(", ")) : t.tabs.role}
                </h3>
                <p className="mt-1 text-sm text-sidebar-foreground">{t.yourRoleBody}</p>
                {CAPABILITY_GROUPS.map((group) => (
                  <section key={group.id} className="mt-6">
                    <h4 className="text-sm font-medium">{t.groups[group.id]}</h4>
                    <ul className="mt-2 divide-y divide-border">
                      {group.capabilities.map((capability) => {
                        const held = perms.includes(capability.perm);
                        const label = t.capabilities[capability.id];
                        return (
                          <li key={capability.id} className="flex min-h-10 items-center justify-between gap-3 py-1.5">
                            <span
                              className={`flex min-w-0 items-start gap-2.5 text-sm leading-5 ${
                                held ? "text-foreground" : "text-sidebar-foreground"
                              }`}
                            >
                              <span className="flex h-5 shrink-0 items-center">
                                <AccessMark access={held ? "do" : "none"} />
                              </span>
                              <span className="min-w-0 break-words">
                                {label}
                                <span className="sr-only">
                                  {" "}
                                  {held ? t.access.allowed : t.access.notAllowed}
                                </span>
                              </span>
                            </span>
                            {held && capability.href && (
                              <a
                                href={`/${lang}${capability.href}`}
                                onClick={close}
                                aria-label={`${t.open} ${label}`}
                                className={`shrink-0 text-sm font-medium ${LINK}`}
                              >
                                {t.open}
                              </a>
                            )}
                          </li>
                        );
                      })}
                    </ul>
                  </section>
                ))}
              </div>
            )}

            <div className="flex items-center justify-between gap-3 border-t border-border p-5 pt-4 sm:px-6">
              {!last && (
                <button
                  type="button"
                  onClick={close}
                  className="flex h-10 items-center rounded-lg px-3 text-sm font-medium text-sidebar-foreground transition-colors hover:bg-accent hover:text-foreground focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
                >
                  {t.skip}
                </button>
              )}
              <div className="ms-auto flex items-center gap-3">
                {view === "journey" && (
                  <span className="text-xs text-sidebar-foreground tabular-nums">{position}</span>
                )}
                {view === "journey" && index > 0 && (
                  <button
                    type="button"
                    onClick={() => setIndex(index - 1)}
                    className="flex h-10 items-center rounded-lg border border-border px-4 text-sm font-medium text-foreground transition-colors hover:border-primary hover:bg-accent focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
                  >
                    {t.back}
                  </button>
                )}
                {last || view === "role" ? (
                  <button
                    type="button"
                    onClick={close}
                    className="flex h-10 items-center rounded-lg bg-primary px-4 text-sm font-medium text-primary-foreground transition-colors hover:bg-primary/90 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
                  >
                    {t.finish}
                  </button>
                ) : (
                  <button
                    type="button"
                    onClick={() => setIndex(index + 1)}
                    className="flex h-10 items-center rounded-lg border border-border px-4 text-sm font-medium text-foreground transition-colors hover:border-primary hover:bg-accent focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
                  >
                    {t.next}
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
