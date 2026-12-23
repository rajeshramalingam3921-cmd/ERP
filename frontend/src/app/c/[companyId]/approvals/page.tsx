"use client";
import Link from "@/components/Link";
import { Fragment, useMemo, useState } from "react";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, dateTime, money } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { ApprovalDetail, ApprovalInbox, ApprovalItem } from "@/lib/types";
import { Alert, Badge, Button, Empty, Field, Loading, Modal, PageHeader } from "@/components/ui";
import { NOTIFICATIONS_CHANGED } from "@/components/NotificationBell";

// Where each document kind is opened in full. Kinds whose id is not a page of its own open the list page.
const DOC_PAGE: Record<string, (id: string) => string> = {
  journals: (id) => `journals/${id}`, "purchase-requisitions": (id) => `purchase-requisitions/${id}`, "purchase-orders": (id) => `purchase-orders/${id}`,
  "supplier-invoices": (id) => `supplier-invoices/${id}`, "supplier-payments": (id) => `supplier-payments/${id}`, "tds-challans": (id) => `tds-challans/${id}`,
  "sales-orders": (id) => `sales-orders/${id}`, "sales-invoices": (id) => `sales-invoices/${id}`, "customer-notes": (id) => `customer-notes/${id}`,
  "stock-adjustments": (id) => `stock-adjustments/${id}`, payroll: (id) => `payroll/${id}`,
  leave: () => "attendance", advances: () => "payroll", reimbursements: () => "payroll", "asset-transactions": () => "assets",
};
const WEB_ONLY_PAGE: Record<string, string> = {
  budgets: "budgets", depreciation: "depreciation", "supplier-debit-notes": "supplier-debit-notes", "contra-vouchers": "contra-vouchers",
  "customer-refunds": "customer-refunds", "year-end": "year-end",
};

export default function MyApprovalsPage() {
  const c = useCompany();
  const { data, error, loading, reload } = useApi<ApprovalInbox>(`${c.base}/approvals`);
  const [kind, setKind] = useState<string>("all");
  const [open, setOpen] = useState<ApprovalItem | null>(null);

  const kinds = useMemo(() => {
    const m = new Map<string, { label: string; count: number }>();
    for (const i of data?.items ?? []) m.set(i.kind, { label: i.kindLabel, count: (m.get(i.kind)?.count ?? 0) + 1 });
    return [...m.entries()];
  }, [data]);
  const items = (data?.items ?? []).filter((i) => kind === "all" || i.kind === kind);

  return (
    <div className="stack">
      <PageHeader title="My Approvals"
        subtitle="Documents waiting for your decision, oldest first. Only documents you are allowed to approve, in your branches, are listed." />
      <Alert>{error}</Alert>
      {data?.truncated && <Alert kind="info">Some document types have more waiting than shown here. Decide these first, or open the document list to see the rest.</Alert>}
      {data && data.webOnly.length > 0 && (
        <div className="card">
          <div className="card-head"><h2>Also waiting (decided on their own page)</h2></div>
          <ul className="card-body quick-links" aria-label="Also waiting">
            {data.webOnly.map((w) => (
              <li key={w.kind}><Link href={`${c.path}/${WEB_ONLY_PAGE[w.kind] ?? "dashboard"}`}>{w.label}</Link> <Badge tone="warn">{w.count}</Badge></li>
            ))}
          </ul>
        </div>
      )}
      <div className="card">
        <div className="card-head">
          <h2>Waiting for you{data ? ` (${data.items.length})` : ""}</h2>
          {kinds.length > 1 && (
            <label className="filters">
              <span className="muted small">Document type</span>
              <select value={kind} onChange={(e) => setKind(e.target.value)} aria-label="Document type">
                <option value="all">All types</option>
                {kinds.map(([k, v]) => <option key={k} value={k}>{v.label} ({v.count})</option>)}
              </select>
            </label>
          )}
        </div>
        {loading && !data ? <Loading /> : items.length === 0 ? (
          <Empty title="Nothing is waiting for your approval.">Documents sent for approval that you may decide appear here.</Empty>
        ) : (
          <div className="table-wrap">
            <table className="table">
              <thead><tr><th>Type</th><th>Reference</th><th>Date</th><th>Details</th><th>Branch</th><th>Prepared by</th><th className="num">Amount</th><th /></tr></thead>
              <tbody>
                {items.map((i) => (
                  <tr key={`${i.kind}-${i.id}`}>
                    <td>{i.kindLabel}</td>
                    <td>{i.reference}</td>
                    <td>{date(i.date)}</td>
                    <td>{i.title}{i.subtitle && <div className="muted small">{i.subtitle}</div>}</td>
                    <td>{i.branchCode ?? "—"}</td>
                    <td>{i.createdByMe ? <Badge tone="info">You</Badge> : (i.createdByName ?? "—")}</td>
                    <td className="num">{i.amount === null ? "—" : money(i.amount)}</td>
                    <td><Button onClick={() => setOpen(i)} aria-label={`Review ${i.kindLabel} ${i.reference}`}>Review</Button></td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </div>
      {open && <Review item={open} onClose={() => setOpen(null)} onDecided={() => { setOpen(null); window.dispatchEvent(new Event(NOTIFICATIONS_CHANGED)); void reload(); }} />}
    </div>
  );
}

function Review({ item, onClose, onDecided }: { item: ApprovalItem; onClose: () => void; onDecided: () => void }) {
  const c = useCompany();
  const url = `${c.base}/approvals/${item.kind}/${item.id}`;
  const { data, error } = useApi<ApprovalDetail>(url);
  const [note, setNote] = useState("");
  const [rejecting, setRejecting] = useState(false);
  const act = useAction();
  const page = DOC_PAGE[item.kind]?.(item.id);

  const approve = () => void act.run(async () => { await api(`${url}/approve`, { method: "POST", body: { note: note.trim() || null } }); onDecided(); });
  const reject = () => void act.run(async () => { await api(`${url}/reject`, { method: "POST", body: { reason: note.trim() } }); onDecided(); });

  return (
    <Modal open title={`${item.kindLabel} ${item.reference}`} onClose={onClose} size="lg"
      footer={<>
        {page && <Link className="btn btn-secondary" href={`${c.path}/${page}`}>Open full document</Link>}
        <span style={{ flex: 1 }} />
        {rejecting
          ? <Button variant="danger" busy={act.busy} disabled={!note.trim()} onClick={reject}>Confirm reject</Button>
          : <Button busy={act.busy} onClick={() => setRejecting(true)}>Reject…</Button>}
        <Button variant="primary" busy={act.busy} disabled={rejecting} onClick={approve}>Approve</Button>
      </>}>
      <div className="stack">
        <Alert>{error ?? act.error}</Alert>
        {item.createdByMe && <Alert kind="warning">You prepared this document. Your company&apos;s approval rules decide whether you may approve it yourself.</Alert>}
        {!data ? <Loading /> : (
          <>
            <dl className="meta-list">
              <dt>Status</dt><dd>{data.item.status}</dd>
              <dt>Prepared by</dt><dd>{data.item.createdByName ?? "—"} · {dateTime(data.item.createdAt)}</dd>
              {data.fields.map((f) => <Fragment key={f.label}><dt>{f.label}</dt><dd>{f.value}</dd></Fragment>)}
            </dl>
            {data.lines.length > 0 && (
              <table className="table">
                <thead><tr><th>Line</th><th>Detail</th><th className="num">Amount</th></tr></thead>
                <tbody>{data.lines.map((l, n) => <tr key={n}><td>{l.description}</td><td>{l.detail ?? ""}</td><td className="num">{l.amount === null ? "" : money(l.amount)}</td></tr>)}</tbody>
              </table>
            )}
          </>
        )}
        <Field label={rejecting ? "Reason for rejecting (required)" : "Note (optional)"}>
          <textarea value={note} maxLength={500} rows={2} onChange={(e) => setNote(e.target.value)} />
        </Field>
      </div>
    </Modal>
  );
}
