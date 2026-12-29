"use client";
import Link from "@/components/Link";
import { Fragment, useMemo, useState } from "react";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, dateTime, money, words } from "@/lib/format";
import { useAction, useApi, useReloadOnReturn } from "@/lib/hooks";
import type { ApprovalDetail, ApprovalInbox, ApprovalItem } from "@/lib/types";
import { Alert, Badge, Button, Empty, Field, Loading, Modal, PageHeader } from "@/components/ui";
import { NOTIFICATIONS_CHANGED, NOTIFICATIONS_NEWS } from "@/components/NotificationBell";
import { useT } from "@/lib/i18n";
import { APPROVAL_PATH } from "@/lib/approvals";

// Where each document kind is opened in full. Kinds whose id is not a page of its own open the list page.
const DOC_PAGE: Record<string, (id: string) => string> = {
  journals: (id) => `journals/${id}`, "purchase-requisitions": (id) => `purchase-requisitions/${id}`, "purchase-orders": (id) => `purchase-orders/${id}`,
  "supplier-invoices": (id) => `supplier-invoices/${id}`, "supplier-payments": (id) => `supplier-payments/${id}`, "tds-challans": (id) => `tds-challans/${id}`,
  "sales-orders": (id) => `sales-orders/${id}`, "sales-invoices": (id) => `sales-invoices/${id}`, "customer-notes": (id) => `customer-notes/${id}`,
  "stock-adjustments": (id) => `stock-adjustments/${id}`, "production-orders": (id) => `production-orders/${id}`, "po-amendments": (id) => `purchase-orders/${id}`, payroll: (id) => `payroll/${id}`,
  leave: () => "attendance", advances: () => "payroll", reimbursements: () => "payroll", "asset-transactions": () => "assets",
};

export default function MyApprovalsPage() {
  const tl = useT();
  const c = useCompany();
  const { data, error, loading, reload } = useApi<ApprovalInbox>(`${c.base}/approvals`, { written: true });
  const [kind, setKind] = useState<string>("all");
  const [open, setOpen] = useState<ApprovalItem | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  useReloadOnReturn(reload, NOTIFICATIONS_NEWS);

  const kinds = useMemo(() => {
    const m = new Map<string, { label: string; count: number }>();
    for (const i of data?.items ?? []) m.set(i.kind, { label: i.kindLabel, count: (m.get(i.kind)?.count ?? 0) + 1 });
    return [...m.entries()];
  }, [data]);
  // The type chosen may have nothing waiting any more: then everything is shown, not an empty list.
  const chosen = kinds.some(([k]) => k === kind) ? kind : "all";
  const items = (data?.items ?? []).filter((i) => chosen === "all" || i.kind === chosen);

  return (
    <div className="stack">
      <PageHeader title="My Approvals"
        subtitle="Documents waiting for your decision, oldest first. Only documents you are allowed to approve, in your branches, are listed."
        actions={<Button busy={loading} onClick={() => void reload()}>{tl("Refresh")}</Button>} />
      <Alert>{error}</Alert>
      <Alert kind="success">{notice}</Alert>
      {data?.truncated && <Alert kind="info">{tl("Some document types have more waiting than shown here. Decide these first, or open the document list to see the rest.")}</Alert>}
      {data && data.webOnly.length > 0 && (
        <div className="card">
          <div className="card-head"><h2>{tl("Also waiting (decided on their own page)")}</h2></div>
          <ul className="card-body quick-links" aria-label={tl("Also waiting")}>
            {data.webOnly.map((w) => (
              <li key={w.kind}><Link href={`${c.path}/${APPROVAL_PATH[w.kind] ?? "dashboard"}`}>{tl(w.label)}</Link> <Badge tone="warn">{w.count}</Badge></li>
            ))}
          </ul>
        </div>
      )}
      <div className="card">
        <div className="card-head">
          <h2>{tl("Waiting for you")}{data ? ` (${data.items.length})` : ""}</h2>
          {kinds.length > 1 && (
            <label className="filters">
              <span className="muted small">{tl("Document type")}</span>
              <select value={chosen} onChange={(e) => setKind(e.target.value)} aria-label={tl("Document type")}>
                <option value="all">{tl("All types")}</option>
                {kinds.map(([k, v]) => <option key={k} value={k}>{tl(v.label)} ({v.count})</option>)}
              </select>
            </label>
          )}
        </div>
        {loading && !data ? <Loading /> : items.length === 0 ? (
          <Empty title="Nothing is waiting for your approval.">{tl("Documents sent for approval that you may decide appear here.")}</Empty>
        ) : (
          <div className="table-wrap">
            <table className="table">
              <thead><tr><th>{tl("Type")}</th><th>{tl("Reference")}</th><th>{tl("Date")}</th><th>{tl("Details")}</th><th>{tl("Branch")}</th><th>{tl("Prepared by")}</th><th className="num">{tl("Amount")}</th><th /></tr></thead>
              <tbody>
                {items.map((i) => (
                  <tr key={`${i.kind}-${i.id}`}>
                    <td>{tl(i.kindLabel)}</td>
                    <td>{i.reference}</td>
                    <td>{date(i.date)}</td>
                    <td>{i.title === i.kindLabel ? tl(i.title) : i.title}{i.subtitle && <div className="muted small">{i.subtitle}</div>}
                      {i.step && <div className="small"><Badge tone="info">{tl("Step {n} of {of}", { n: i.step.number, of: i.step.of })}</Badge> {i.step.label}</div>}</td>
                    <td>{i.branchCode ?? "—"}</td>
                    <td>{i.createdByMe ? <Badge tone="info">{tl("You")}</Badge> : (i.createdByName ?? "—")}</td>
                    <td className="num">{i.amount === null ? "—" : money(i.amount)}</td>
                    <td><Button onClick={() => { setNotice(null); setOpen(i); }} aria-label={tl("Review {kindLabel} {reference}", { kindLabel: tl(i.kindLabel), reference: i.reference })}>{tl("Review")}</Button></td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </div>
      {open && <Review item={open} onClose={() => setOpen(null)} onDecided={(message) => { setOpen(null); setNotice(message ?? null); window.dispatchEvent(new Event(NOTIFICATIONS_CHANGED)); void reload(); }} />}
    </div>
  );
}

function Review({ item, onClose, onDecided }: { item: ApprovalItem; onClose: () => void; onDecided: (message?: string) => void }) {
  const tl = useT();
  const c = useCompany();
  const url = `${c.base}/approvals/${item.kind}/${item.id}`;
  const { data, error } = useApi<ApprovalDetail>(url, { written: true });
  const [note, setNote] = useState("");
  const [rejecting, setRejecting] = useState(false);
  const act = useAction();
  const page = DOC_PAGE[item.kind]?.(item.pageId ?? item.id);
  const step = data?.item.step ?? item.step;

  const approve = () => void act.run(async () => {
    const d = await api<ApprovalDetail>(`${url}/approve`, { method: "POST", body: { note: note.trim() || null } });
    onDecided(d.item.status === "PendingApproval" ? tl("Your approval is recorded. The document now waits for the next step.") : undefined);
  });
  const reject = () => void act.run(async () => { await api(`${url}/reject`, { method: "POST", body: { reason: note.trim() } }); onDecided(); });

  return (
    <Modal open title={`${tl(item.kindLabel)} ${item.reference}`} onClose={onClose} size="lg"
      footer={<>
        {page && <Link className="btn btn-secondary" href={`${c.path}/${page}`}>{tl("Open full document")}</Link>}
        <span style={{ flex: 1 }} />
        {rejecting
          ? <Button variant="danger" busy={act.busy} disabled={!note.trim()} onClick={reject}>{tl("Confirm reject")}</Button>
          : <Button busy={act.busy} onClick={() => setRejecting(true)}>{tl("Reject…")}</Button>}
        <Button variant="primary" busy={act.busy} disabled={rejecting} onClick={approve}>{step && step.number < step.of ? tl("Approve step {n} of {of}", { n: step.number, of: step.of }) : tl("Approve")}</Button>
      </>}>
      <div className="stack">
        <Alert>{error ?? act.error}</Alert>
        {item.createdByMe && <Alert kind="warning">{tl("You prepared this document. Your company's approval rules decide whether you may approve it yourself.")}</Alert>}
        {!data ? <Loading /> : (
          <>
            <dl className="meta-list">
              <dt>{tl("Status")}</dt><dd>{tl(words(data.item.status))}</dd>
              <dt>{tl("Prepared by")}</dt><dd>{data.item.createdByName ?? "—"} · {dateTime(data.item.createdAt)}</dd>
              {data.fields.map((f) => <Fragment key={f.label}><dt>{tl(f.label)}</dt><dd>{f.value}</dd></Fragment>)}
            </dl>
            {data.lines.length > 0 && (
              <table className="table">
                <thead><tr><th>{tl("Line")}</th><th>{tl("Detail")}</th><th className="num">{tl("Amount")}</th></tr></thead>
                <tbody>{data.lines.map((l, n) => <tr key={n}><td>{l.description}</td><td>{l.detail ?? ""}</td><td className="num">{l.amount === null ? "" : money(l.amount)}</td></tr>)}</tbody>
              </table>
            )}
          </>
        )}
        <Field label={rejecting ? tl("Reason for rejecting (required)") : tl("Note (optional)")}>
          <textarea value={note} maxLength={500} rows={2} onChange={(e) => setNote(e.target.value)} />
        </Field>
      </div>
    </Modal>
  );
}
