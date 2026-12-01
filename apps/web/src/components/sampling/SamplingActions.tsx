"use client";

import { useCallback, useEffect, useId, useRef, useState, useTransition } from "react";
import Link from "next/link";
import { AlertIcon } from "@/components/icons";
import {
  approveSamplingRound,
  rejectSamplingRound,
  sendSamplingRound,
  type SamplingActionState,
} from "@/lib/actions/sampling";
import { claimOverlay, isTopmost, releaseOverlay } from "@/lib/dialogKeys";
import type { Dict, Lang } from "@/lib/i18n/getDict";

const BTN =
  "flex h-10 items-center gap-2 rounded-lg px-4 text-sm font-medium transition-opacity focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring";
const GHOST =
  "flex h-10 items-center gap-2 rounded-lg border border-border px-4 text-sm font-medium text-sidebar-foreground transition-colors hover:border-primary hover:bg-accent focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring";
const TEXTAREA =
  "mt-1.5 min-h-20 w-full rounded-lg border border-input bg-background p-3 text-sm text-foreground placeholder:text-sidebar-foreground focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring";

export type SamplingActionsProps = {
  lang: Lang;
  dict: Dict;
  roundId: string;
  status: string;
  canSend: boolean;
  canDecide: boolean;
};

/**
 * Decision panel for a sampling round (CostingActions mirror): Draft shows the
 * send command, Sent shows approve + reject. Approve and reject are dialogKeys
 * overlays (claim/release, Escape unwinds the topmost, focus restores to the
 * trigger); reject demands a reason — blocked client-side first, re-checked by
 * the server action. Without the permission the buttons render disabled with a
 * title hint (ApproveButton pattern — the ruled wrong-role behavior). Banners
 * key off the stable problem codes; the 409 SMP_ROUND_REVISION_CONFLICT gets
 * the refresh banner with no revision refetch (R-FE-6: no expectedRevision
 * anywhere). Approved/Rejected rounds render no actions at all.
 */
export function SamplingActions({ lang, dict, roundId, status, canSend, canDecide }: SamplingActionsProps) {
  const t = dict.sampling;
  const [sendState, setSendState] = useState<SamplingActionState>({ status: "idle" });
  const [sendPending, startSend] = useTransition();
  const [approveState, setApproveState] = useState<SamplingActionState>({ status: "idle" });
  const [approvePending, startApprove] = useTransition();
  const [rejectState, setRejectState] = useState<SamplingActionState>({ status: "idle" });
  const [rejectPending, startReject] = useTransition();
  const [reason, setReason] = useState("");
  // "none" | which overlay is open; the two panels are mutually exclusive branches.
  const [open, setOpen] = useState<"none" | "approve" | "reject">("none");
  const approveTriggerRef = useRef<HTMLButtonElement>(null);
  const rejectTriggerRef = useRef<HTMLButtonElement>(null);
  const lastOpenRef = useRef<"approve" | "reject">("approve");
  const panelRef = useRef<HTMLDivElement>(null);
  // The trigger and the panel are mutually exclusive branches, so the ref is
  // null while a panel is open; restore focus in an effect after the Cancel
  // commit remounts the trigger (a direct focus() call in the handler is dead).
  const restoreFocusRef = useRef(false);
  useEffect(() => {
    if (open === "none" && restoreFocusRef.current) {
      restoreFocusRef.current = false;
      (lastOpenRef.current === "approve" ? approveTriggerRef : rejectTriggerRef).current?.focus();
    }
    if (open !== "none") lastOpenRef.current = open;
  }, [open]);
  const titleId = useId();
  const bodyId = useId();
  // Snapshot of the action state taken when a panel opens: the panel's banner
  // only renders for state objects produced after this open, so an error from
  // a previous attempt cannot survive a cancel-reopen (ReleasePanel discipline).
  const [openedState, setOpenedState] = useState<SamplingActionState | null>(null);
  const reloadHref = `/${lang}/sampling/${roundId}`;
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
        "button:not([disabled]), a[href], textarea:not([disabled])",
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

  const onSend = () =>
    startSend(async () => {
      setSendState({ status: "idle" });
      const result = await sendSamplingRound(lang, roundId);
      // redirect() on success unwinds with its own sentinel — only failures land here.
      setSendState(result);
    });

  const onApprove = () =>
    startApprove(async () => {
      setApproveState({ status: "idle" });
      const result = await approveSamplingRound(lang, roundId);
      setApproveState(result);
    });

  const onReject = () => {
    // Client-side required gate: an empty reason never reaches the server.
    if (!reason.trim()) {
      setRejectState({ status: "error", fieldErrors: { reason: [t.errors.reasonRequired] } });
      return;
    }
    startReject(async () => {
      setRejectState({ status: "idle" });
      const result = await rejectSamplingRound(lang, roundId, reason);
      setRejectState(result);
    });
  };

  const isDraft = status === "Draft";
  const isSent = status === "Sent";

  // Conflict from any action: refresh banner (no revision refetch — R-FE-6).
  const conflict = [sendState, approveState, rejectState].find((s) => s.status === "conflict") ?? null;

  if (!isDraft && !isSent) return null;

  return (
    <section aria-label={t.actions.panel} className="rounded-lg border border-border bg-card p-6">
      {conflict && (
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
      {sendState.status === "error" && sendState.message && (
        <div role="alert" className="mb-4 flex gap-3 rounded-lg bg-lighterror p-4">
          <span aria-hidden="true" className="mt-0.5 text-error">
            <AlertIcon />
          </span>
          <p className="min-w-0 text-sm font-medium">{sendState.message}</p>
        </div>
      )}
      <div className="flex flex-wrap items-center gap-3">
        {isDraft && (
          <div className="flex flex-col gap-1">
            <button
              type="button"
              onClick={onSend}
              disabled={!canSend || sendPending}
              title={canSend ? undefined : t.actions.noPermHint}
              className={`${BTN} bg-primary text-primary-foreground transition-opacity hover:opacity-90 disabled:cursor-not-allowed disabled:opacity-60`}
            >
              {sendPending ? t.actions.sending : t.actions.send}
            </button>
            {!canSend && <p className="text-xs text-sidebar-foreground">{t.actions.noPermHint}</p>}
          </div>
        )}
        {isSent && open === "none" && (
          <div className="flex flex-wrap items-center gap-3">
            <button
              type="button"
              ref={approveTriggerRef}
              onClick={() => {
                setOpenedState(approveState);
                setOpen("approve");
              }}
              disabled={!canDecide}
              title={canDecide ? undefined : t.actions.noPermHint}
              className={`${BTN} bg-primary text-primary-foreground transition-opacity hover:opacity-90 disabled:cursor-not-allowed disabled:opacity-60`}
            >
              {t.actions.approve}
            </button>
            <button
              type="button"
              ref={rejectTriggerRef}
              onClick={() => {
                setOpenedState(rejectState);
                // Fresh panel: a fieldError/message from a previous attempt must not survive cancel-reopen.
                setRejectState({ status: "idle" });
                setOpen("reject");
              }}
              disabled={!canDecide}
              title={canDecide ? undefined : t.actions.noPermHint}
              className={`${GHOST} disabled:cursor-not-allowed disabled:opacity-60 disabled:hover:border-border disabled:hover:bg-transparent`}
            >
              {t.actions.reject}
            </button>
            {!canDecide && <p className="text-xs text-sidebar-foreground">{t.actions.noPermHint}</p>}
          </div>
        )}
        {isSent && open === "approve" && (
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
                <p id={titleId} className="text-sm font-medium">{t.actions.approveConfirm}</p>
                <p id={bodyId} className="mt-0.5 text-sm text-sidebar-foreground">{t.actions.approveBody}</p>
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
                {t.actions.approve}
              </button>
            </div>
          </div>
        )}
        {isSent && open === "reject" && (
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
              <div className="min-w-0 flex-1">
                <p id={titleId} className="text-sm font-medium">{t.actions.rejectReason}</p>
                <p id={bodyId} className="mt-0.5 text-sm text-sidebar-foreground">{t.actions.rejectReasonPlaceholder}</p>
                <label htmlFor="sampling-reject-reason" className="sr-only">{t.actions.rejectReason}</label>
                <textarea
                  id="sampling-reject-reason"
                  rows={3}
                  autoFocus
                  dir="auto"
                  placeholder={t.actions.rejectReasonPlaceholder}
                  value={reason}
                  onChange={(e) => {
                    setReason(e.target.value);
                    if (rejectState.status === "error") setRejectState({ status: "idle" });
                  }}
                  aria-required="true"
                  aria-invalid={rejectState.fieldErrors?.reason ? true : undefined}
                  aria-describedby={rejectState.fieldErrors?.reason ? "sampling-reject-reason-error" : undefined}
                  className={TEXTAREA}
                />
                {rejectState.fieldErrors?.reason?.[0] && (
                  <p id="sampling-reject-reason-error" className="mt-1 text-xs text-error">
                    {rejectState.fieldErrors.reason[0]}
                  </p>
                )}
              </div>
            </div>
            {rejectState.status === "error" && rejectState.message && rejectState !== openedState && (
              <div role="alert" className="mt-4 flex gap-3 rounded-lg bg-lighterror p-4">
                <span aria-hidden="true" className="mt-0.5 text-error">
                  <AlertIcon />
                </span>
                <p className="min-w-0 text-sm font-medium">{rejectState.message}</p>
              </div>
            )}
            <div className="mt-4 flex items-center justify-end gap-2">
              <button type="button" onClick={cancel} className={GHOST}>
                {t.form.cancel}
              </button>
              <button
                type="button"
                disabled={rejectPending}
                onClick={onReject}
                className={`${BTN} bg-primary text-primary-foreground disabled:opacity-60`}
              >
                {rejectPending ? t.actions.rejecting : t.actions.reject}
              </button>
            </div>
          </div>
        )}
      </div>
    </section>
  );
}
