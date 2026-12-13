"use client";
import { useEffect, useRef } from "react";
import { STATUS_LABEL } from "@/lib/format";

export function Button({ variant = "secondary", busy, children, ...p }: React.ButtonHTMLAttributes<HTMLButtonElement> & { variant?: "primary" | "secondary" | "danger" | "ghost"; busy?: boolean }) {
  return (
    <button {...p} className={`btn btn-${variant} ${p.className ?? ""}`} disabled={p.disabled || busy} aria-busy={busy || undefined}>
      {busy && <span className="spinner sm" aria-hidden />}
      {children}
    </button>
  );
}

export function Field({ label, hint, error, children, wide, required }: { label: string; hint?: string; error?: string; children: React.ReactNode; wide?: boolean; required?: boolean }) {
  return (
    <label className={`field ${wide ? "wide" : ""}`}>
      <span className="field-label">{label}{required && <span aria-hidden="true"> *</span>}</span>
      {children}
      {hint && !error && <span className="field-hint">{hint}</span>}
      {error && <span className="field-error">{error}</span>}
    </label>
  );
}

export function PageHeader({ title, subtitle, actions }: { title: string; subtitle?: React.ReactNode; actions?: React.ReactNode }) {
  return (
    <div className="page-header">
      <div>
        <h1>{title}</h1>
        {subtitle && <p className="muted">{subtitle}</p>}
      </div>
      {actions && <div className="page-actions no-print">{actions}</div>}
    </div>
  );
}

export function Alert({ kind, tone, children }: { kind?: "error" | "success" | "info" | "warning"; tone?: "good" | "info" | "warn" | "bad"; children: React.ReactNode }) {
  if (!children) return null;
  const resolved: "error" | "success" | "info" | "warning" = kind ?? (tone ? ({ good: "success", info: "info", warn: "warning", bad: "error" } as const)[tone] : "error");
  const icon = { error: "⛔", success: "✓", info: "ℹ", warning: "⚠" }[resolved];
  return <div className={`alert alert-${resolved}`} role={resolved === "error" ? "alert" : "status"}><span aria-hidden>{icon}</span><div>{children}</div></div>;
}

export function Loading({ label = "Loading…" }: { label?: string }) {
  return <div className="loading" role="status"><span className="spinner" aria-hidden /> {label}</div>;
}

export function Empty({ title, children }: { title: string; children?: React.ReactNode }) {
  return <div className="empty"><strong>{title}</strong>{children && <div className="muted">{children}</div>}</div>;
}

export function StatusBadge({ status }: { status: string }) {
  return <span className={`badge badge-${status.toLowerCase()}`}>{STATUS_LABEL[status] ?? status}</span>;
}

export function Badge({ children, tone = "neutral" }: { children: React.ReactNode; tone?: "neutral" | "good" | "warn" | "bad" | "info" }) {
  return <span className={`badge tone-${tone}`}>{children}</span>;
}

export function Modal({ title, open, onClose, children, footer, size = "md" }: { title: string; open: boolean; onClose: () => void; children: React.ReactNode; footer?: React.ReactNode; size?: "md" | "lg" }) {
  const ref = useRef<HTMLDialogElement>(null);
  useEffect(() => {
    const d = ref.current;
    if (!d) return;
    if (open && !d.open) d.showModal();
    if (!open && d.open) d.close();
  }, [open]);
  return (
    <dialog ref={ref} className={`modal modal-${size}`} onClose={onClose} onCancel={onClose} aria-labelledby="modal-title">
      {open && (
        <>
          <div className="modal-head"><h2 id="modal-title">{title}</h2><button className="icon-btn" onClick={onClose} aria-label="Close">✕</button></div>
          <div className="modal-body">{children}</div>
          {footer && <div className="modal-foot">{footer}</div>}
        </>
      )}
    </dialog>
  );
}

export function Pagination({ page, pageSize, total, onPage }: { page: number; pageSize: number; total: number; onPage: (p: number) => void }) {
  const pages = Math.max(1, Math.ceil(total / pageSize));
  return (
    <div className="pagination no-print">
      <span className="muted">{total === 0 ? "No records" : `${(page - 1) * pageSize + 1}–${Math.min(page * pageSize, total)} of ${total}`}</span>
      <div className="row gap-sm">
        <Button onClick={() => onPage(page - 1)} disabled={page <= 1}>‹ Previous</Button>
        <span className="muted">Page {page} / {pages}</span>
        <Button onClick={() => onPage(page + 1)} disabled={page >= pages}>Next ›</Button>
      </div>
    </div>
  );
}

export function Tabs<T extends string>({ tabs, value, onChange }: { tabs: { id: T; label: string }[]; value: T; onChange: (t: T) => void }) {
  return (
    <div className="tabs" role="tablist">
      {tabs.map((t) => (
        <button key={t.id} role="tab" aria-selected={value === t.id} className={value === t.id ? "active" : ""} onClick={() => onChange(t.id)}>{t.label}</button>
      ))}
    </div>
  );
}
