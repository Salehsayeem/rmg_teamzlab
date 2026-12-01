"use client";

import { useCallback, useEffect, useId, useRef, useState, useTransition } from "react";
import Link from "next/link";
import { AlertIcon } from "@/components/icons";
import { releaseProductionOrder, type ProductionActionState } from "@/lib/actions/production";
import { claimOverlay, isTopmost, releaseOverlay } from "@/lib/dialogKeys";
import type { Dict, Lang } from "@/lib/i18n/getDict";

const BTN =
  "flex h-10 items-center gap-2 rounded-lg px-4 text-sm font-medium transition-opacity focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring";
const GHOST =
  "flex h-10 items-center gap-2 rounded-lg border border-border px-4 text-sm font-medium text-sidebar-foreground transition-colors hover:border-primary hover:bg-accent focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring";

export type ProductionActionsProps = {
  lang: Lang;
  dict: Dict;
  orderId: string;
  status: string;
  canRelease: boolean;
};

/**
 * Decision panel for a production order (CostingActions approve-panel mirror,
 * minus the revision note — R-FE-6): Draft shows the release command behind a
 * confirm panel; Released rounds render no actions at all. The panel is a
 * dialogKeys overlay (claim/release, Escape unwinds the topmost, focus restores
 * to the trigger). Without the permission the button renders disabled with a
 * title hint (ApproveButton pattern). Banners key off the stable problem codes;
 * the 409 ENG_ORDER_REVISION_CONFLICT gets the refresh banner with no revision
 * refetch (R-FE-6: no expectedRevision anywhere).
 */
export function ProductionActions({ lang, dict, orderId, status, canRelease }: ProductionActionsProps) {
  const t = dict.production;
  const [releaseState, setReleaseState] = useState<ProductionActionState>({ status: "idle" });
  const [releasePending, startRelease] = useTransition();
  const [open, setOpen] = useState<"none" | "release">("none");
  const triggerRef = useRef<HTMLButtonElement>(null);
  const panelRef = useRef<HTMLDivElement>(null);
  // The trigger and the panel are mutually exclusive branches, so the ref is
  // null while a panel is open; restore focus in an effect after the Cancel
  // commit remounts the trigger (a direct focus() call in the handler is dead).
  const restoreFocusRef = useRef(false);
  useEffect(() => {
    if (open === "none" && restoreFocusRef.current) {
      restoreFocusRef.current = false;
      triggerRef.current?.focus();
    }
  }, [open]);
  const titleId = useId();
  const bodyId = useId();
  const reloadHref = `/${lang}/production/${orderId}`;
  const cancel = useCallback(() => {
    restoreFocusRef.current = true;
    setOpen("none");
  }, []);
  // Alertdialog semantics: Escape closes the topmost overlay (restoring focus
  // to its trigger) and Tab cycles inside the panel. The listener sits on
  // document (not the panel's own onKeyDown) so it still fires when focus has
  // escaped the panel; isTopmost leaves a co-open drawer/tour in charge.
  useEffect(() => {
    if (open === "none") return;
    const overlay = claimOverlay();
    const onKey = (event: KeyboardEvent) => {
      if (!isTopmost(overlay)) return;
      if (event.key === "Escape") {
        event.preventDefault();
        cancel();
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
        event.preventDefault();
        (event.shiftKey ? last : first).focus();
        return;
      }
      if (event.shiftKey && document.activeElement === first) {
        event.preventDefault();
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
  }, [open, cancel]);

  const onRelease = () =>
    startRelease(async () => {
      setReleaseState({ status: "idle" });
      const result = await releaseProductionOrder(lang, orderId);
      // redirect() on success unwinds with its own sentinel — only failures land here.
      setReleaseState(result);
    });

  const isDraft = status === "Draft";

  if (!isDraft) return null;

  return (
    <section aria-label={t.actions.panel} className="rounded-lg border border-border bg-card p-6">
      {releaseState.status === "conflict" && (
        <div role="alert" className="mb-4 flex flex-wrap items-center gap-3 rounded-lg bg-lightwarning p-4">
          <span aria-hidden="true" className="text-warning">
            <AlertIcon />
          </span>
          <p className="text-sm font-medium">{t.errors.conflict}</p>
          <Link
            href={reloadHref}
            className="ms-auto flex h-9 items-center rounded-lg border border-border bg-background px-3 text-sm font-medium transition-colors hover:border-primary hover:bg-accent focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
          >
            {t.actions.refresh}
          </Link>
        </div>
      )}
      {releaseState.status === "error" && releaseState.message && (
        <div role="alert" className="mb-4 flex gap-3 rounded-lg bg-lighterror p-4">
          <span aria-hidden="true" className="mt-0.5 text-error">
            <AlertIcon />
          </span>
          <p className="min-w-0 text-sm font-medium">{releaseState.message}</p>
        </div>
      )}
      {open === "none" ? (
        <button
          type="button"
          ref={triggerRef}
          onClick={() => setOpen("release")}
          disabled={!canRelease || releasePending}
          title={canRelease ? undefined : t.actions.noPermHint}
          className={`${BTN} bg-primary text-primary-foreground transition-opacity hover:opacity-90 disabled:cursor-not-allowed disabled:opacity-60`}
        >
          {releasePending ? t.actions.releasing : t.actions.release}
        </button>
      ) : (
        <div
          ref={panelRef}
          role="alertdialog"
          aria-labelledby={titleId}
          aria-describedby={bodyId}
          className="w-full rounded-lg border border-border bg-card p-4"
        >
          <div className="flex gap-3">
            <span aria-hidden="true" className="mt-0.5 text-warning">
              <AlertIcon />
            </span>
            <div className="min-w-0">
              <p id={titleId} className="text-sm font-medium">{t.actions.releaseConfirm}</p>
              <p id={bodyId} className="mt-0.5 text-sm text-sidebar-foreground">{t.actions.releaseBody}</p>
            </div>
          </div>
          <div className="mt-4 flex items-center justify-end gap-2">
            <button type="button" autoFocus onClick={cancel} className={GHOST}>
              {t.form.cancel}
            </button>
            <button
              type="button"
              disabled={releasePending}
              onClick={onRelease}
              className={`${BTN} bg-primary text-primary-foreground disabled:opacity-60`}
            >
              {releasePending ? t.actions.releasing : t.actions.release}
            </button>
          </div>
        </div>
      )}
    </section>
  );
}
