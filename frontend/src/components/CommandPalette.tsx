"use client";
import { useEffect, useLayoutEffect, useMemo, useRef, useState } from "react";
import { useRouter } from "next/navigation";
import { useT } from "@/lib/i18n";
import { useCompany } from "@/lib/company";

export type CommandEntry = {
  id: string;
  section: string;
  label: string;
  href: string;
  keywords?: string;
  shortcut?: string;
  perm?: string | string[];
};

const QUICK_VOUCHERS: CommandEntry[] = [
  { id: "v-contra", section: "Quick Vouchers (Tally Keys)", label: "New Contra Voucher", href: "contra-vouchers/new", keywords: "cash bank transfer f4", shortcut: "F4", perm: "payments.create" },
  { id: "v-payment", section: "Quick Vouchers (Tally Keys)", label: "New Supplier Payment", href: "supplier-payments/new", keywords: "pay vendor bank f5", shortcut: "F5", perm: "payments.create" },
  { id: "v-receipt", section: "Quick Vouchers (Tally Keys)", label: "New Customer Receipt", href: "customer-receipts/new", keywords: "receive money f6", shortcut: "F6", perm: "receipts.create" },
  { id: "v-journal", section: "Quick Vouchers (Tally Keys)", label: "New Journal Voucher", href: "journals/new", keywords: "jv gl entry f7", shortcut: "F7", perm: "journal.create" },
  { id: "v-sales-inv", section: "Quick Vouchers (Tally Keys)", label: "New Sales Invoice (Tax Invoice)", href: "sales-invoices/new", keywords: "bill customer gst f8", shortcut: "F8", perm: "sales.invoice" },
  { id: "v-purch-inv", section: "Quick Vouchers (Tally Keys)", label: "New Supplier Invoice (Purchase Bill)", href: "supplier-invoices/new", keywords: "vendor bill purchase f9", shortcut: "F9", perm: "purchase.invoice" },
  { id: "v-so", section: "Quick Vouchers (Tally Keys)", label: "New Sales Order", href: "sales-orders/new", keywords: "order customer", perm: "sales.create" },
  { id: "v-po", section: "Quick Vouchers (Tally Keys)", label: "New Purchase Order", href: "purchase-orders/new", keywords: "order vendor", perm: "purchase.create" },
  { id: "v-quote", section: "Quick Vouchers (Tally Keys)", label: "New Quotation", href: "quotations/new", keywords: "estimate quote", perm: "sales.create" },
  { id: "v-pos", section: "Quick Vouchers (Tally Keys)", label: "Open Retail POS Counter", href: "pos", keywords: "pos billing barcode thermal receipt cash counter", perm: ["sales.invoice", "receipts.create"] },
  { id: "v-prod", section: "Quick Vouchers (Tally Keys)", label: "New Production Order", href: "production-orders/new", keywords: "manufacturing work order bom", perm: "inventory.adjust" },
];

const HOTKEY_ROUTES: Record<string, { href: string; perm: string }> = {
  F4: { href: "contra-vouchers/new", perm: "payments.create" },
  F5: { href: "supplier-payments/new", perm: "payments.create" },
  F6: { href: "customer-receipts/new", perm: "receipts.create" },
  F7: { href: "journals/new", perm: "journal.create" },
  F8: { href: "sales-invoices/new", perm: "sales.invoice" },
  F9: { href: "supplier-invoices/new", perm: "purchase.invoice" },
};

function isTypingTarget(el: EventTarget | null): boolean {
  if (!(el instanceof HTMLElement)) return false;
  const tag = el.tagName;
  return tag === "INPUT" || tag === "TEXTAREA" || tag === "SELECT" || el.isContentEditable;
}

export function CommandPalette({ navItems }: { navItems: CommandEntry[] }) {
  const t = useT();
  const c = useCompany();
  const router = useRouter();
  const [open, setOpen] = useState(false);
  const [helpOpen, setHelpOpen] = useState(false);
  const [query, setQuery] = useState("");
  const [active, setActive] = useState(0);
  const inputRef = useRef<HTMLInputElement>(null);

  const allowed = useMemo(() => {
    const can = (p?: string | string[]) => !p || (Array.isArray(p) ? p.some(c.has) : c.has(p));
    return [...QUICK_VOUCHERS, ...navItems].filter((x) => can(x.perm));
  }, [c, navItems]);

  const results = useMemo(() => {
    const q = query.trim().toLowerCase();
    if (!q) return allowed.slice(0, 18);
    const terms = q.split(/\s+/);
    return allowed.filter((item) => {
      const hay = `${item.label} ${t(item.label)} ${item.section} ${t(item.section)} ${item.keywords ?? ""} ${item.shortcut ?? ""}`.toLowerCase();
      return terms.every((t) => hay.includes(t));
    }).slice(0, 24);
  }, [allowed, query, t]);

  useEffect(() => {
    setActive(0);
  }, [query, open]);

  useEffect(() => {
    if (open) setTimeout(() => inputRef.current?.focus(), 0);
  }, [open]);

  // Registered once, before the first paint, so the shortcuts work as soon as the page is visible; the handler reads the
  // latest state through a ref instead of re-subscribing on every change.
  const latest = useRef({ c, open, helpOpen, router });
  latest.current = { c, open, helpOpen, router };
  useLayoutEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      const { c, open, helpOpen, router } = latest.current;
      // Alt+G (Tally Go To) or Ctrl/Cmd+K
      if ((e.altKey && !e.ctrlKey && !e.metaKey && e.key.toLowerCase() === "g")
        || ((e.ctrlKey || e.metaKey) && !e.altKey && e.key.toLowerCase() === "k")) {
        e.preventDefault();
        setHelpOpen(false);
        setOpen((v) => !v);
        setQuery("");
        return;
      }
      if (e.key === "Escape") {
        if (open) { setOpen(false); e.preventDefault(); }
        else if (helpOpen) { setHelpOpen(false); e.preventDefault(); }
        return;
      }
      if (open || helpOpen || isTypingTarget(e.target)) return;

      if (e.key === "?" && !e.ctrlKey && !e.metaKey && !e.altKey) {
        e.preventDefault();
        setHelpOpen(true);
        return;
      }
      if (!e.ctrlKey && !e.metaKey && !e.altKey && !e.shiftKey && HOTKEY_ROUTES[e.key]) {
        const target = HOTKEY_ROUTES[e.key];
        if (c.has(target.perm)) {
          e.preventDefault();
          router.push(`${c.path}/${target.href}`);
        }
      }
    };
    window.addEventListener("keydown", onKeyDown);
    return () => window.removeEventListener("keydown", onKeyDown);
  }, []);

  const go = (item: CommandEntry) => {
    setOpen(false);
    setQuery("");
    router.push(`${c.path}/${item.href}`);
  };

  return (
    <>
      <button type="button" className="goto-btn hide-sm" onClick={() => { setQuery(""); setOpen(true); }}
        title={t("Go To search (Alt+G or Ctrl+K)")}>
        <span>{t("Go To…")}</span>
        <kbd>Alt+G</kbd>
      </button>
      <button type="button" className="icon-btn hide-sm" onClick={() => setHelpOpen(true)}
        aria-label={t("Keyboard shortcuts")} title={t("Keyboard shortcuts (?)")}>?</button>

      {open && (
        <div className="modal-backdrop" role="dialog" aria-modal="true" aria-label={t("Go To command palette")} onClick={() => setOpen(false)}>
          <div className="cmd-palette" onClick={(e) => e.stopPropagation()}>
            <div className="cmd-head">
              <input ref={inputRef} value={query} onChange={(e) => setQuery(e.target.value)}
                placeholder={t("Type any voucher, report, or master (e.g. Trial Balance, GSTR, BOM, F8)…")}
                onKeyDown={(e) => {
                  if (e.key === "ArrowDown") { e.preventDefault(); setActive((a) => Math.min(a + 1, Math.max(0, results.length - 1))); }
                  else if (e.key === "ArrowUp") { e.preventDefault(); setActive((a) => Math.max(a - 1, 0)); }
                  else if (e.key === "Enter" && results[active]) { e.preventDefault(); go(results[active]); }
                }} />
              <kbd>Esc</kbd>
            </div>
            <div className="cmd-list" role="listbox">
              {results.length === 0 ? (
                <div className="cmd-empty muted">{t("No matching screens or vouchers.")}</div>
              ) : results.map((item, idx) => (
                <button key={item.id} type="button" role="option" aria-selected={idx === active}
                  className={`cmd-item ${idx === active ? "active" : ""}`}
                  onMouseEnter={() => setActive(idx)} onClick={() => go(item)}>
                  <div>
                    <div className="cmd-label">{t(item.label)}</div>
                    <div className="cmd-sec muted small">{t(item.section)}</div>
                  </div>
                  {item.shortcut && <kbd>{item.shortcut}</kbd>}
                </button>
              ))}
            </div>
            <div className="cmd-foot small muted">
              <span><kbd>↑</kbd> <kbd>↓</kbd> {t("Navigate")}</span>
              <span><kbd>Enter</kbd> {t("Open page")}</span>
              <span><kbd>F4</kbd>–<kbd>F9</kbd> {t("Vouchers")}</span>
              <span><kbd>?</kbd> {t("All shortcuts")}</span>
            </div>
          </div>
        </div>
      )}

      {helpOpen && (
        <div className="modal-backdrop" role="dialog" aria-modal="true" aria-label="Keyboard shortcuts" onClick={() => setHelpOpen(false)}>
          <div className="modal" onClick={(e) => e.stopPropagation()}>
            <div className="card-head">
              <h2>Tally-style Keyboard Shortcuts</h2>
              <button className="icon-btn" onClick={() => setHelpOpen(false)} aria-label="Close">✕</button>
            </div>
            <div className="card-body">
              <p className="muted small" style={{ marginTop: 0 }}>Function keys work anywhere outside text inputs.</p>
              <table className="table">
                <thead><tr><th>Key</th><th>Action</th></tr></thead>
                <tbody>
                  <tr><td><kbd>Alt+G</kbd> / <kbd>Ctrl+K</kbd></td><td>Open Go To global search</td></tr>
                  <tr><td><kbd>F4</kbd></td><td>New Contra Voucher</td></tr>
                  <tr><td><kbd>F5</kbd></td><td>New Supplier Payment</td></tr>
                  <tr><td><kbd>F6</kbd></td><td>New Customer Receipt</td></tr>
                  <tr><td><kbd>F7</kbd></td><td>New Journal Voucher</td></tr>
                  <tr><td><kbd>F8</kbd></td><td>New Sales Invoice</td></tr>
                  <tr><td><kbd>F9</kbd></td><td>New Supplier Invoice</td></tr>
                  <tr><td><kbd>?</kbd></td><td>Show this shortcuts reference</td></tr>
                </tbody>
              </table>
            </div>
          </div>
        </div>
      )}
    </>
  );
}
