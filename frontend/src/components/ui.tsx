"use client";
import { useEffect, useLayoutEffect, useRef, useState } from "react";
import { STATUS_LABEL, words } from "@/lib/format";
import { listenOnTop } from "@/lib/hooks";
import { useT } from "@/lib/i18n";

/** Plain-text props are translated (English source text is the key); anything else is shown as given. */
const tr = (t: (s: string) => string, x: React.ReactNode) => (typeof x === "string" ? t(x) : x);

export function Button({ variant = "secondary", busy, children, ...p }: React.ButtonHTMLAttributes<HTMLButtonElement> & { variant?: "primary" | "secondary" | "danger" | "ghost"; busy?: boolean }) {
  const t = useT();
  return (
    <button {...p} className={`btn btn-${variant} ${p.className ?? ""}`} disabled={p.disabled || busy} aria-busy={busy || undefined}>
      {busy && <span className="spinner sm" aria-hidden />}
      {tr(t, children)}
    </button>
  );
}

/** `broad`: in a row of filters, more room for the long names of ledgers. */
export function Field({ label, hint, error, children, wide, broad, required }: { label: string; hint?: string; error?: string; children: React.ReactNode; wide?: boolean; broad?: boolean; required?: boolean }) {
  const t = useT();
  return (
    <label className={`field ${wide ? "wide" : ""} ${broad ? "broad" : ""}`}>
      <span className="field-label">{t(label)}{required && <span aria-hidden="true"> *</span>}</span>
      {children}
      {hint && !error && <span className="field-hint">{t(hint)}</span>}
      {error && <span className="field-error">{error}</span>}
    </label>
  );
}

export function PageHeader({ title, subtitle, actions }: { title: string; subtitle?: React.ReactNode; actions?: React.ReactNode }) {
  const t = useT();
  return (
    <div className="page-header">
      <div>
        <h1>{t(title)}</h1>
        {subtitle && <p className="muted">{tr(t, subtitle)}</p>}
      </div>
      {actions && <div className="page-actions no-print">{actions}</div>}
    </div>
  );
}

export function Alert({ kind, tone, children }: { kind?: "error" | "success" | "info" | "warning"; tone?: "good" | "info" | "warn" | "bad"; children: React.ReactNode }) {
  if (!children) return null;
  const resolved: "error" | "success" | "info" | "warning" = kind ?? (tone ? ({ good: "success", info: "info", warn: "warning", bad: "error" } as const)[tone] : "error");
  const icon = { error: "⛔", success: "✓", info: "ℹ", warning: "⚠" }[resolved];
  return <div className={`alert alert-${resolved}`} role={resolved === "error" ? "alert" : "status"}><span aria-hidden>{icon}</span><div><AlertText>{children}</AlertText></div></div>;
}

function AlertText({ children }: { children: React.ReactNode }) { const t = useT(); return <>{tr(t, children)}</>; }

export function Loading({ label = "Loading…" }: { label?: string }) {
  const t = useT();
  return <div className="loading" role="status"><span className="spinner" aria-hidden /> {t(label)}</div>;
}

export function Empty({ title, children }: { title: string; children?: React.ReactNode }) {
  const t = useT();
  return <div className="empty"><strong>{t(title)}</strong>{children && <div className="muted">{tr(t, children)}</div>}</div>;
}

export function StatusBadge({ status }: { status: string }) {
  const t = useT();
  return <span className={`badge badge-${status.toLowerCase()}`}>{t(STATUS_LABEL[status] ?? words(status))}</span>;
}

export function Badge({ children, tone = "neutral" }: { children: React.ReactNode; tone?: "neutral" | "good" | "warn" | "bad" | "info" }) {
  const t = useT();
  return <span className={`badge tone-${tone}`}>{tr(t, children)}</span>;
}

export function Modal({ title, open, onClose, children, footer, size = "md" }: { title: string; open: boolean; onClose: () => void; children: React.ReactNode; footer?: React.ReactNode; size?: "md" | "lg" }) {
  const ref = useRef<HTMLDialogElement>(null);
  const t = useT();
  const [refusal, setRefusal] = useState<string | null>(null);
  useEffect(() => {
    const d = ref.current;
    if (!d) return;
    if (open && !d.open) d.showModal();
    if (!open && d.open) d.close();
    if (!open) return;
    setRefusal(null);
    return listenOnTop(setRefusal);
  }, [open]);
  // Many dialogs show the refusal themselves, at the top: then that one is brought into view, and it is not told twice.
  useLayoutEffect(() => {
    const d = ref.current, said = refusal && d?.querySelector(".modal-refusal")?.textContent;
    const own = said && [...d.querySelectorAll(".modal-body .alert-error")].find((a) => a.textContent === said);
    if (own) { own.scrollIntoView({ block: "nearest" }); setRefusal(null); }
  }, [refusal]);
  return (
    <dialog ref={ref} className={`modal modal-${size}`} onClose={onClose} onCancel={onClose} aria-labelledby="modal-title">
      {open && (
        <>
          <div className="modal-head"><h2 id="modal-title">{t(title)}</h2><button className="icon-btn" onClick={onClose} aria-label={t("Close")}>✕</button></div>
          <div className="modal-body">{children}</div>
          {refusal && <div className="modal-refusal"><Alert>{refusal}</Alert></div>}
          {footer && <div className="modal-foot">{footer}</div>}
        </>
      )}
    </dialog>
  );
}

export function Pagination({ page, pageSize, total, onPage }: { page: number; pageSize: number; total: number; onPage: (p: number) => void }) {
  const pages = Math.max(1, Math.ceil(total / pageSize));
  const t = useT();
  return (
    <div className="pagination no-print">
      <span className="muted">{total === 0 ? t("No records") : t("{from}–{to} of {total}", { from: (page - 1) * pageSize + 1, to: Math.min(page * pageSize, total), total })}</span>
      <div className="row gap-sm">
        <Button onClick={() => onPage(page - 1)} disabled={page <= 1}>‹ {t("Previous")}</Button>
        <span className="muted">{t("Page {page} / {pages}", { page, pages })}</span>
        <Button onClick={() => onPage(page + 1)} disabled={page >= pages}>{t("Next")} ›</Button>
      </div>
    </div>
  );
}

export function Tabs<T extends string>({ tabs, value, onChange }: { tabs: { id: T; label: string }[]; value: T; onChange: (t: T) => void }) {
  const tt = useT();
  return (
    <div className="tabs" role="tablist">
      {tabs.map((t) => (
        <button key={t.id} role="tab" aria-selected={value === t.id} className={value === t.id ? "active" : ""} onClick={() => onChange(t.id)}>{tt(t.label)}</button>
      ))}
    </div>
  );
}
