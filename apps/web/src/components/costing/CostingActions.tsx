"use client";

import { useCallback, useEffect, useId, useMemo, useRef, useState, useTransition } from "react";
import Link from "next/link";
import { AlertIcon } from "@/components/icons";
import { approveCosting, submitCosting, type CostingActionState } from "@/lib/actions/costing";
import { claimOverlay, isTopmost, releaseOverlay } from "@/lib/dialogKeys";
import type { Dict, Lang } from "@/lib/i18n/getDict";

const BTN =
  "flex h-10 items-center gap-2 rounded-lg px-4 text-sm font-medium transition-opacity focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring";
const GHOST =
  "flex h-10 items-center gap-2 rounded-lg border border-border px-4 text-sm font-medium text-sidebar-foreground transition-colors hover:border-primary hover:bg-accent focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring";

export type CostingActionsProps = {
  lang: Lang;
  dict: Dict;
  sheetId: string;
  status: string;
  revision: number;
  canSubmit: boolean;
  canApprove: boolean;
};

export function CostingActions({ lang, dict, sheetId, status, revision, canSubmit, canApprove }: CostingActionsProps) {
  const t = dict.costing;
  const [submitState, setSubmitState] = useState<CostingActionState>({ status: "idle" });
  const [submitPending, startSubmit] = useTransition();
  const [approveState, setApproveState] = useState<CostingActionState>({ status: "idle" });
  const [approvePending, startApprove] = useTransition();
  const [open, setOpen] = useState(false);
  const triggerRef = useRef<HTMLButtonElement>(null);
  const panelRef = useRef<HTMLDivElement>(null);
  // The trigger and the panel are mutually exclusive branches, so the ref is
  // null while the panel is open; restore focus in an effect after the Cancel
  // commit remounts the trigger (a direct focus() call in the handler is dead).
  const restoreFocusRef = useRef(false);
  useEffect(() => {
    if (!open && restoreFocusRef.current) {
      restoreFocusRef.current = false;
      triggerRef.current?.focus();
    }
  }, [open]);
  const titleId = useId();
  const bodyId = useId();
  // Snapshot of the action state taken when the panel opens: the banner only
  // renders for state objects produced after this open, so an error from a
  // previous attempt cannot survive a cancel-reopen (ReleasePanel discipline).
  const [openedState, setOpenedState] = useState<CostingActionState | null>(null);
  const reloadHref = `/${lang}/costing/${sheetId}`;
  const cancel = useCallback(() => {
    restoreFocusRef.current = true;
    setOpen(false);
  }, []);
  // Alertdialog semantics: Escape closes (restoring focus to the trigger) and
  // Tab cycles inside the panel. The listener sits on document (not the panel's
  // own onKeyDown) so it still fires when focus has escaped the panel.
  useEffect(() => {
    if (!open) return;
    const overlay = claimOverlay();
    const onKey = (event: KeyboardEvent) => {
      // Co-open: a newer overlay (drawer, tour) owns the keys until it closes.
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

  // One Idempotency-Key per logical approve attempt: stable while the sheet and
  // revision stay the same (a retry after a lost response replays), regenerated
  // after a successful approve or any revision change.
  // eslint-disable-next-line react-hooks/exhaustive-deps
  const approveKey = useMemo(() => crypto.randomUUID(), [sheetId, revision]);

  const onSubmit = () =>
    startSubmit(async () => {
      setSubmitState({ status: "idle" });
      const result = await submitCosting(lang, sheetId);
      // redirect() on success unwinds with its own sentinel — only failures land here.
      setSubmitState(result);
    });

  const onApprove = () =>
    startApprove(async () => {
      setApproveState({ status: "idle" });
      const result = await approveCosting(lang, sheetId, revision, approveKey);
      // redirect() on success unwinds with its own sentinel — only failures land here.
      setApproveState(result);
    });

  const isDraft = status === "Draft";
  const isSubmitted = status === "Submitted";

  // Conflict from either action: banner with a refresh-to-current-revision affordance.
  const conflict =
    submitState.status === "conflict" ? submitState : approveState.status === "conflict" ? approveState : null;

  // Draft and Submitted are the only states with something to do here — an Approved
  // sheet renders no actions card at all (SamplingActions discipline).
  if (!isDraft && !isSubmitted) return null;

  // The section is named by what it offers: a Draft is submitted, a Submitted sheet approved.
  const sectionName = isDraft ? t.actions.submit : t.actions.approve;

  return (
    <section aria-label={sectionName} className="rounded-lg border border-border bg-card p-6">
      {conflict && (
        <div role="alert" className="mb-4 flex flex-wrap items-center gap-3 rounded-lg bg-lightwarning p-4">
          <span aria-hidden="true" className="text-warning">
            <AlertIcon />
          </span>
          <p className="text-sm font-medium">{t.actions.conflict}</p>
          {conflict.currentRevision !== undefined && (
            <p className="text-sm text-sidebar-foreground">
              {t.actions.currentRevision}: {conflict.currentRevision}
            </p>
          )}
          <Link
            href={reloadHref}
            className="ms-auto flex h-9 items-center rounded-lg border border-border bg-background px-3 text-sm font-medium transition-colors hover:border-primary hover:bg-accent focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
          >
            {t.actions.refresh}
          </Link>
        </div>
      )}
      {submitState.status === "error" && submitState.message && (
        <div role="alert" className="mb-4 flex gap-3 rounded-lg bg-lighterror p-4">
          <span aria-hidden="true" className="mt-0.5 text-error">
            <AlertIcon />
          </span>
          <p className="min-w-0 text-sm font-medium">{submitState.message}</p>
        </div>
      )}
      <div className="flex flex-wrap items-center gap-3">
        {isDraft && (
          <div className="flex flex-col gap-1">
            <button
              type="button"
              onClick={onSubmit}
              disabled={!canSubmit || submitPending}
              title={!canSubmit ? t.perm.submitHint : undefined}
              className={`${BTN} bg-primary text-primary-foreground transition-opacity hover:opacity-90 disabled:opacity-60`}
            >
              {submitPending ? t.actions.submitting : t.actions.submit}
            </button>
            {!canSubmit && <p className="text-xs text-sidebar-foreground">{t.perm.submitHint}</p>}
          </div>
        )}
        {isSubmitted && !open && (
          <div className="flex items-center gap-3">
            <button
              type="button"
              ref={triggerRef}
              onClick={() => {
                setOpenedState(approveState);
                setOpen(true);
              }}
              disabled={!canApprove}
              title={!canApprove ? t.perm.approveHint : undefined}
              className={`${BTN} bg-primary text-primary-foreground transition-opacity hover:opacity-90 disabled:opacity-60`}
            >
              {t.actions.approve}
            </button>
            {!canApprove && <p className="text-xs text-sidebar-foreground">{t.perm.approveHint}</p>}
          </div>
        )}
        {isSubmitted && open && (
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
                <p id={titleId} className="text-sm font-medium">{t.actions.approveTitle}</p>
                <p id={bodyId} className="mt-0.5 text-sm text-sidebar-foreground">{t.actions.approveBody}</p>
                <p className="mt-0.5 text-sm text-sidebar-foreground">{t.actions.revisionLabel}: {revision}</p>
                <p className="mt-0.5 text-sm text-sidebar-foreground">{t.actions.makerChecker}</p>
              </div>
            </div>
            {approveState.status === "error" && approveState.message && approveState !== openedState && (
              <div role="alert" className="mt-4 flex gap-3 rounded-lg bg-lighterror p-4">
                <span aria-hidden="true" className="mt-0.5 text-error">
                  <AlertIcon />
                </span>
                <p className="min-w-0 text-sm font-medium">{approveState.message}</p>
              </div>
            )}
            <div className="mt-4 flex items-center justify-end gap-2">
              <button type="button" autoFocus onClick={cancel} className={GHOST}>
                {t.form.cancel}
              </button>
              <button
                type="button"
                disabled={approvePending}
                onClick={onApprove}
                className={`${BTN} bg-primary text-primary-foreground disabled:opacity-60`}
              >
                {approvePending ? t.actions.approving : t.actions.approve}
              </button>
            </div>
          </div>
        )}
      </div>
    </section>
  );
}
