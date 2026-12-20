"use client";
import Link from "next/link";
import { useMemo, useState } from "react";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, dateTime, money, rupees } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { Alert, Badge, Button, Empty, Field, Loading, PageHeader, StatusBadge } from "@/components/ui";

type ApprovalItem = {
  kind: string;
  kindLabel: string;
  id: string;
  reference: string;
  date: string;
  title: string;
  subtitle: string | null;
  amount: number | null;
  status: string;
  branchCode: string | null;
  createdByName: string | null;
  createdAt: string;
  createdByMe: boolean;
  attachmentType: string | null;
};

type ApprovalCount = {
  kind: string;
  label: string;
  count: number;
};

type ApprovalInbox = {
  items: ApprovalItem[];
  webOnly: ApprovalCount[];
  truncated: boolean;
};

type ApprovalField = {
  label: string;
  value: string;
};

type ApprovalLine = {
  description: string;
  detail: string | null;
  amount: number | null;
};

type ApprovalDetail = {
  item: ApprovalItem;
  fields: ApprovalField[];
  lines: ApprovalLine[];
};

type OwnershipFilter = "all" | "actionable" | "mine";

function sourceDocumentHref(companyPath: string, kind: string, id: string): string | null {
  switch (kind) {
    case "journals": return `${companyPath}/journals/${id}`;
    case "purchase-requisitions": return `${companyPath}/purchase-requisitions/${id}`;
    case "purchase-orders": return `${companyPath}/purchase-orders/${id}`;
    case "supplier-invoices": return `${companyPath}/supplier-invoices/${id}`;
    case "supplier-payments": return `${companyPath}/supplier-payments/${id}`;
    case "tds-challans": return `${companyPath}/tds-challans/${id}`;
    case "sales-orders": return `${companyPath}/sales-orders/${id}`;
    case "sales-invoices": return `${companyPath}/sales-invoices/${id}`;
    case "customer-notes": return `${companyPath}/customer-notes/${id}`;
    case "stock-adjustments": return `${companyPath}/stock-adjustments/${id}`;
    case "payroll": return `${companyPath}/payroll/${id}`;
    case "leave": return `${companyPath}/attendance`;
    case "advances": return `${companyPath}/payroll`;
    case "reimbursements": return `${companyPath}/payroll`;
    case "asset-transactions": return `${companyPath}/assets`;
    default: return null;
  }
}

function webOnlyHref(companyPath: string, kind: string): string {
  switch (kind) {
    case "budgets": return `${companyPath}/budgets`;
    case "depreciation": return `${companyPath}/depreciation`;
    case "supplier-debit-notes": return `${companyPath}/supplier-debit-notes`;
    case "contra-vouchers": return `${companyPath}/contra-vouchers`;
    case "customer-refunds": return `${companyPath}/customer-refunds`;
    case "year-end": return `${companyPath}/year-end`;
    default: return `${companyPath}/${kind}`;
  }
}

export default function ApprovalsInboxPage() {
  const c = useCompany();
  const { data: inbox, error, loading, reload } = useApi<ApprovalInbox>(`${c.base}/approvals`);

  const [kindFilter, setKindFilter] = useState("");
  const [ownershipFilter, setOwnershipFilter] = useState<OwnershipFilter>("all");
  const [search, setSearch] = useState("");
  const [selected, setSelected] = useState<{ kind: string; id: string } | null>(null);
  const [decisionNote, setDecisionNote] = useState("");
  const [rejectHint, setRejectHint] = useState<string | null>(null);

  const act = useAction();

  const detailPath = selected ? `${c.base}/approvals/${selected.kind}/${selected.id}` : null;
  const { data: detail, error: detailError, loading: detailLoading } = useApi<ApprovalDetail>(detailPath);

  const items = inbox?.items ?? [];
  const webOnly = inbox?.webOnly ?? [];

  const summary = useMemo(() => {
    const total = items.length;
    const actionable = items.filter((i) => !i.createdByMe).length;
    const waitingOther = items.filter((i) => i.createdByMe).length;
    const webOnlyTotal = webOnly.reduce((sum, w) => sum + w.count, 0);
    return { total, actionable, waitingOther, webOnlyTotal };
  }, [items, webOnly]);

  const kindOptions = useMemo(() => {
    const map = new Map<string, { kind: string; label: string; count: number }>();
    for (const item of items) {
      const existing = map.get(item.kind);
      if (existing) existing.count += 1;
      else map.set(item.kind, { kind: item.kind, label: item.kindLabel, count: 1 });
    }
    return Array.from(map.values()).sort((a, b) => a.label.localeCompare(b.label));
  }, [items]);

  const filteredItems = useMemo(() => {
    const q = search.trim().toLowerCase();
    return items.filter((item) => {
      if (kindFilter && item.kind !== kindFilter) return false;
      if (ownershipFilter === "actionable" && item.createdByMe) return false;
      if (ownershipFilter === "mine" && !item.createdByMe) return false;
      if (!q) return true;
      return (
        item.reference.toLowerCase().includes(q) ||
        item.title.toLowerCase().includes(q) ||
        (item.subtitle ?? "").toLowerCase().includes(q) ||
        item.kindLabel.toLowerCase().includes(q) ||
        (item.createdByName ?? "").toLowerCase().includes(q) ||
        (item.branchCode ?? "").toLowerCase().includes(q)
      );
    });
  }, [items, kindFilter, ownershipFilter, search]);

  const selectItem = (item: ApprovalItem) => {
    if (selected?.kind === item.kind && selected.id === item.id) {
      setSelected(null);
      return;
    }
    setSelected({ kind: item.kind, id: item.id });
    setDecisionNote("");
    setRejectHint(null);
    act.setError(null);
  };

  const approve = (item: ApprovalItem) =>
    act.run(async () => {
      setRejectHint(null);
      await api<ApprovalDetail>(`${c.base}/approvals/${item.kind}/${item.id}/approve`, {
        method: "POST",
        body: { note: decisionNote.trim() || null },
      });
      setDecisionNote("");
      setSelected(null);
      await reload();
    }, `Approved ${item.kindLabel.toLowerCase()} ${item.reference}.`);

  const reject = (item: ApprovalItem) => {
    const reason = decisionNote.trim();
    if (!reason) {
      setRejectHint("Enter a rejection reason before rejecting.");
      return;
    }
    setRejectHint(null);
    void act.run(async () => {
      await api<ApprovalDetail>(`${c.base}/approvals/${item.kind}/${item.id}/reject`, {
        method: "POST",
        body: { reason },
      });
      setDecisionNote("");
      setSelected(null);
      await reload();
    }, `Rejected ${item.kindLabel.toLowerCase()} ${item.reference}.`);
  };

  const selectedSourceHref = detail ? sourceDocumentHref(c.path, detail.item.kind, detail.item.id) : null;

  return (
    <div className="stack">
      <PageHeader
        title="Approval inbox"
        subtitle="Review and decide pending approvals across Finance, Procurement, Sales, Inventory, HR, Payroll and Assets with maker-checker enforcement."
        actions={
          <>
            <Link href={`${c.path}/workflows`}><Button variant="ghost">Approval workflows</Button></Link>
            <Button variant="secondary" busy={loading} onClick={() => void reload()}>Refresh</Button>
          </>
        }
      />

      <Alert>{error}</Alert>
      <Alert>{act.error}</Alert>
      <Alert kind="success">{act.notice}</Alert>
      {inbox?.truncated && (
        <Alert kind="warning">
          Showing the oldest 50 pending documents per document type. Approve or filter by type to see additional pending items.
        </Alert>
      )}

      {loading && !inbox ? (
        <Loading label="Loading pending approvals…" />
      ) : (
        <div className="stack">
          {/* Summary cards */}
          <div className="grid grid-4">
            <div className="stat card">
              <div className="stat-label">Total pending</div>
              <div className="stat-value">{summary.total}</div>
              <div className="stat-sub">Documents awaiting decision in inbox</div>
            </div>
            <div className="stat card">
              <div className="stat-label">Actionable by me</div>
              <div className={`stat-value ${summary.actionable > 0 ? "" : "pos"}`}>{summary.actionable}</div>
              <div className="stat-sub">Ready for your approval or rejection</div>
            </div>
            <div className="stat card">
              <div className="stat-label">Waiting for another approver</div>
              <div className="stat-value" style={summary.waitingOther > 0 ? { color: "var(--warn)" } : undefined}>
                {summary.waitingOther}
              </div>
              <div className="stat-sub">Maker-checker: prepared by you</div>
            </div>
            <div className="stat card">
              <div className="stat-label">Web-only queues</div>
              <div className="stat-value">{summary.webOnlyTotal}</div>
              <div className="stat-sub">
                {webOnly.length > 0 ? `${webOnly.length} queue(s) decided on full screens` : "No items in web-only queues"}
              </div>
            </div>
          </div>

          {/* Web-only queues with direct links */}
          {webOnly.length > 0 && (
            <div className="card">
              <div className="card-head">
                <h2>Web-only approval queues</h2>
                <span className="small muted">These documents are reviewed and decided on their dedicated full screens</span>
              </div>
              <div className="card-body">
                <div className="row wrap gap-sm">
                  {webOnly.map((w) => (
                    <Link key={w.kind} href={webOnlyHref(c.path, w.kind)}>
                      <Button variant="secondary">
                        <span>{w.label}</span>
                        <Badge tone="warn">{w.count}</Badge>
                      </Button>
                    </Link>
                  ))}
                </div>
              </div>
            </div>
          )}

          {/* Filters */}
          <div className="filters">
            <Field label="Document type">
              <select aria-label="Document type" value={kindFilter} onChange={(e) => setKindFilter(e.target.value)}>
                <option value="">All document types ({items.length})</option>
                {kindOptions.map((opt) => (
                  <option key={opt.kind} value={opt.kind}>
                    {opt.label} ({opt.count})
                  </option>
                ))}
              </select>
            </Field>
            <Field label="Actionability">
              <select
                aria-label="Actionability"
                value={ownershipFilter}
                onChange={(e) => setOwnershipFilter(e.target.value as OwnershipFilter)}
              >
                <option value="all">All pending ({items.length})</option>
                <option value="actionable">Actionable by me ({summary.actionable})</option>
                <option value="mine">Prepared by me ({summary.waitingOther})</option>
              </select>
            </Field>
            <Field label="Search" wide={false}>
              <input
                aria-label="Search approvals"
                placeholder="Reference, title, preparer, branch…"
                value={search}
                onChange={(e) => setSearch(e.target.value)}
              />
            </Field>
          </div>

          {/* Queue list + Detail inspection panel */}
          <div className={selected ? "grid grid-3" : "stack"}>
            <div className="card">
              <div className="card-head">
                <h2>Pending documents ({filteredItems.length})</h2>
                {(kindFilter || ownershipFilter !== "all" || search) && (
                  <Button
                    variant="ghost"
                    onClick={() => {
                      setKindFilter("");
                      setOwnershipFilter("all");
                      setSearch("");
                    }}
                  >
                    Clear filters
                  </Button>
                )}
              </div>
              {filteredItems.length === 0 ? (
                <Empty title={items.length === 0 ? "You are all caught up!" : "No pending documents match your filter."}>
                  {items.length === 0
                    ? "There are no pending approvals waiting in your inbox."
                    : "Try clearing the search or type filter."}
                </Empty>
              ) : (
                <div className="table-wrap">
                  <table>
                    <thead>
                      <tr>
                        <th>Type</th>
                        <th>Reference &amp; Date</th>
                        <th>Document</th>
                        <th>Branch</th>
                        <th>Prepared by</th>
                        <th className="num">Amount</th>
                        <th />
                      </tr>
                    </thead>
                    <tbody>
                      {filteredItems.map((item) => {
                        const isSelected = selected?.kind === item.kind && selected.id === item.id;
                        return (
                          <tr
                            key={`${item.kind}-${item.id}`}
                            className="clickable"
                            style={isSelected ? { background: "var(--accent-soft)" } : undefined}
                            onClick={() => selectItem(item)}
                          >
                            <td>
                              <Badge tone="info">{item.kindLabel}</Badge>
                            </td>
                            <td>
                              <div className="mono">{item.reference}</div>
                              <div className="small muted">{date(item.date)}</div>
                            </td>
                            <td>
                              <div><strong>{item.title}</strong></div>
                              {item.subtitle && <div className="small muted">{item.subtitle}</div>}
                            </td>
                            <td>{item.branchCode ? <span className="mono">{item.branchCode}</span> : <span className="muted">—</span>}</td>
                            <td>
                              <div>{item.createdByName ?? "—"}</div>
                              {item.createdByMe && <Badge tone="warn">Maker-checker</Badge>}
                            </td>
                            <td className="num">
                              {item.amount !== null && item.amount !== undefined ? <strong>{rupees(item.amount)}</strong> : <span className="muted">—</span>}
                            </td>
                            <td className="num">
                              <Button
                                variant={isSelected ? "primary" : "ghost"}
                                onClick={(e) => {
                                  e.stopPropagation();
                                  selectItem(item);
                                }}
                              >
                                {isSelected ? "Inspecting" : "Inspect"}
                              </Button>
                            </td>
                          </tr>
                        );
                      })}
                    </tbody>
                  </table>
                </div>
              )}
            </div>

            {/* Expandable Detail Drawer / Side Panel */}
            {selected && (
              <div className="card">
                <div className="card-head">
                  <h2>Document details</h2>
                  <button className="icon-btn" aria-label="Close detail panel" onClick={() => setSelected(null)}>✕</button>
                </div>
                <div className="card-body stack">
                  <Alert>{detailError}</Alert>
                  {detailLoading && !detail ? (
                    <Loading label="Loading document details…" />
                  ) : detail && (
                    <>
                      <div className="row wrap gap-sm">
                        <Badge tone="info">{detail.item.kindLabel}</Badge>
                        <StatusBadge status={detail.item.status} />
                        {detail.item.createdByMe && <Badge tone="warn">Maker-checker · Prepared by you</Badge>}
                      </div>

                      <div>
                        <div className="mono" style={{ fontWeight: 650 }}>{detail.item.reference}</div>
                        <h3 style={{ margin: "4px 0 2px" }}>{detail.item.title}</h3>
                        {detail.item.subtitle && <div className="small muted">{detail.item.subtitle}</div>}
                        <div className="small muted" style={{ marginTop: 4 }}>
                          Date: {date(detail.item.date)}
                          {detail.item.branchCode ? ` · Branch ${detail.item.branchCode}` : ""}
                          {detail.item.createdByName ? ` · By ${detail.item.createdByName}` : ""}
                          {` · Submitted ${dateTime(detail.item.createdAt)}`}
                        </div>
                        {detail.item.amount !== null && detail.item.amount !== undefined && (
                          <div style={{ marginTop: 8, fontSize: 18, fontWeight: 650 }}>
                            {rupees(detail.item.amount)}
                          </div>
                        )}
                      </div>

                      {selectedSourceHref && (
                        <div>
                          <Link href={selectedSourceHref} className="small">
                            Open full document screen →
                          </Link>
                        </div>
                      )}

                      {detail.fields.length > 0 && (
                        <div>
                          <h3>Summary fields</h3>
                          <div
                            style={{
                              display: "grid",
                              gridTemplateColumns: "repeat(auto-fill, minmax(160px, 1fr))",
                              gap: "8px 12px",
                              padding: 12,
                              borderRadius: "var(--radius-sm)",
                              background: "var(--surface-2)",
                              border: "1px solid var(--border)",
                            }}
                          >
                            {detail.fields.map((f, idx) => (
                              <div key={`${f.label}-${idx}`}>
                                <div className="small muted">{f.label}</div>
                                <div style={{ fontWeight: 550 }}>{f.value}</div>
                              </div>
                            ))}
                          </div>
                        </div>
                      )}

                      {detail.lines.length > 0 && (
                        <div>
                          <h3>Line items ({detail.lines.length})</h3>
                          <div className="table-wrap" style={{ border: "1px solid var(--border)", borderRadius: "var(--radius-sm)" }}>
                            <table>
                              <thead>
                                <tr>
                                  <th>Description</th>
                                  <th className="num">Amount</th>
                                </tr>
                              </thead>
                              <tbody>
                                {detail.lines.map((line, idx) => (
                                  <tr key={idx}>
                                    <td>
                                      <div>{line.description}</div>
                                      {line.detail && <div className="small muted">{line.detail}</div>}
                                    </td>
                                    <td className="num">
                                      {line.amount !== null && line.amount !== undefined ? money(line.amount) : "—"}
                                    </td>
                                  </tr>
                                ))}
                              </tbody>
                            </table>
                          </div>
                        </div>
                      )}

                      {/* Decision form */}
                      <div style={{ borderTop: "1px solid var(--border)", paddingTop: 14 }} className="stack">
                        {detail.item.createdByMe && (
                          <Alert kind="warning">
                            Maker-checker control: you prepared this document, so a different authorized approver must approve or reject it.
                          </Alert>
                        )}
                        <Field
                          label="Decision note / rejection reason"
                          hint="Optional when approving; required when rejecting."
                          error={rejectHint ?? undefined}
                        >
                          <textarea
                            aria-label="Decision note or rejection reason"
                            maxLength={500}
                            disabled={detail.item.createdByMe}
                            placeholder={detail.item.createdByMe ? "Disabled for your own submission (maker-checker)" : "Add an approval note or reason for rejection…"}
                            value={decisionNote}
                            onChange={(e) => {
                              setDecisionNote(e.target.value);
                              if (rejectHint) setRejectHint(null);
                            }}
                          />
                        </Field>
                        <div className="row gap-sm">
                          <Button
                            variant="primary"
                            busy={act.busy}
                            disabled={detail.item.createdByMe}
                            onClick={() => void approve(detail.item)}
                          >
                            Approve
                          </Button>
                          <Button
                            variant="danger"
                            busy={act.busy}
                            disabled={detail.item.createdByMe}
                            onClick={() => reject(detail.item)}
                          >
                            Reject
                          </Button>
                        </div>
                      </div>
                    </>
                  )}
                </div>
              </div>
            )}
          </div>
        </div>
      )}
    </div>
  );
}
