"use client";
import { useState } from "react";
import { api, qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, words } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { Bom } from "@/lib/phase10Types";
import type { Item, Paged } from "@/lib/types";
import type { Eco } from "@/lib/enterpriseP5Types";
import type { Ecr, EcrStatus } from "@/lib/phase3bTypes";
import { Alert, Badge, Button, Empty, Field, Loading, PageHeader } from "@/components/ui";
import { BranchSelect, defaultBranchId } from "@/components/purchasing";
import { useT } from "@/lib/i18n";

const TONE: Record<EcrStatus, "neutral" | "info" | "good" | "bad"> = { Draft: "neutral", Submitted: "info", Accepted: "good", Rejected: "bad", Cancelled: "neutral" };

/** 15 Engineering change requests: a problem or improvement raised on a product, accepted by a second person, then carried out by a change order (ECO). */
export default function ChangeRequestsPage() {
  const tl = useT();
  const c = useCompany();
  const [status, setStatus] = useState<EcrStatus | "">("");
  const list = useApi<Ecr[]>(`${c.base}/engineering-changes/requests${qs({ status: status || undefined })}`);
  const canManage = c.has("plm.manage");
  const canApprove = c.has("plm.approve");
  const items = useApi<Paged<Item>>(canManage ? `${c.base}/items?type=Stock&pageSize=200` : null);
  const boms = useApi<Bom[]>(canManage ? `${c.base}/manufacturing/boms` : null);
  const ecos = useApi<Eco[]>(canManage ? `${c.base}/engineering-changes` : null);
  const act = useAction();
  const blank = { branchId: defaultBranchId(c.branches), itemId: "", bomId: "", title: "", problem: "", proposedChange: "", priority: "Normal" as "Normal" | "Urgent" };
  const [f, setF] = useState<typeof blank | null>(null);
  const [note, setNote] = useState<Record<string, string>>({});
  const [link, setLink] = useState<Record<string, string>>({});

  const create = () => f && void act.run(async () => {
    await api(`${c.base}/engineering-changes/requests`, { method: "POST", body: { ...f, bomId: f.bomId || null, proposedChange: f.proposedChange || null } });
    setF(null); list.reload();
  });
  const step = (r: Ecr, action: string, body?: object) => void act.run(async () => {
    await api(`${c.base}/engineering-changes/requests/${r.id}/${action}`, { method: "POST", body });
    list.reload();
  });
  const itemBoms = (itemId: string) => (boms.data ?? []).filter((b) => b.finishedItemId === itemId);

  return (
    <>
      <PageHeader title="Engineering change requests" subtitle="Raise a product problem or improvement before designing the change"
        actions={canManage && !f ? <Button variant="primary" onClick={() => setF(blank)}>{tl("New request")}</Button> : undefined} />
      <p className="muted small">{tl("A request is accepted or rejected by a PLM approver who did not submit it. An accepted request is carried out by an engineering change order (ECO) on the product's BOM; link the ECO here to keep the history together.")}</p>
      {f && (
        <div className="card"><div className="card-body"><div className="form-grid">
          <Field label="Branch"><BranchSelect value={f.branchId} onChange={(id) => setF({ ...f, branchId: id })} /></Field>
          <Field label="Product" required><select aria-label={tl("Product")} value={f.itemId} onChange={(e) => setF({ ...f, itemId: e.target.value, bomId: "" })}>
            <option value="">{tl("Choose…")}</option>{(items.data?.items ?? []).map((i) => <option key={i.id} value={i.id}>{i.code} · {i.name}</option>)}</select></Field>
          <Field label="BOM"><select aria-label={tl("BOM")} value={f.bomId} onChange={(e) => setF({ ...f, bomId: e.target.value })}>
            <option value="">{tl("None")}</option>{itemBoms(f.itemId).map((b) => <option key={b.id} value={b.id}>{b.code}</option>)}</select></Field>
          <Field label="Priority"><select aria-label={tl("Priority")} value={f.priority} onChange={(e) => setF({ ...f, priority: e.target.value as "Normal" | "Urgent" })}>
            <option value="Normal">{tl("Normal")}</option><option value="Urgent">{tl("Urgent")}</option></select></Field>
          <Field label="Title" required wide><input aria-label={tl("Title")} value={f.title} maxLength={200} onChange={(e) => setF({ ...f, title: e.target.value })} /></Field>
          <Field label="Problem or improvement" required wide><textarea aria-label={tl("Problem")} rows={2} value={f.problem} maxLength={2000} onChange={(e) => setF({ ...f, problem: e.target.value })} /></Field>
          <Field label="Proposed change" wide><textarea aria-label={tl("Proposed change")} rows={2} value={f.proposedChange} maxLength={2000} onChange={(e) => setF({ ...f, proposedChange: e.target.value })} /></Field>
        </div>
          <Button variant="primary" busy={act.busy} disabled={!f.itemId || !f.title.trim() || !f.problem.trim()} onClick={create}>{tl("Save draft")}</Button>
          <Button variant="ghost" onClick={() => setF(null)}>{tl("Close")}</Button>
        </div></div>
      )}
      <div className="filters"><select aria-label={tl("Status filter")} value={status} onChange={(e) => setStatus(e.target.value as EcrStatus | "")}>
        <option value="">{tl("All statuses")}</option>{(["Draft", "Submitted", "Accepted", "Rejected", "Cancelled"] as EcrStatus[]).map((s) => <option key={s} value={s}>{tl(s)}</option>)}</select></div>
      <Alert>{act.error ?? list.error}</Alert>
      {list.loading && !list.data ? <Loading /> : !list.data?.length ? <Empty title="No change requests." /> : (
        <div className="card"><div className="table-wrap"><table data-testid="ecrs">
          <thead><tr><th>{tl("Number")}</th><th>{tl("Product")}</th><th>{tl("Title")}</th><th>{tl("Priority")}</th><th>{tl("Status")}</th><th>{tl("Change order")}</th><th>{tl("Actions")}</th></tr></thead>
          <tbody>{list.data.map((r) => (
            <tr key={r.id}>
              <td className="mono">{r.number ?? tl("Draft")}</td><td>{r.itemCode} · {r.itemName}{r.bomCode && <div className="muted small">{tl("BOM {bomCode}", { bomCode: r.bomCode })}</div>}</td>
              <td>{r.title}<div className="muted small">{r.problem}</div>{r.decisionNote && <div className="small">{tl("Note: {decisionNote}", { decisionNote: r.decisionNote })}</div>}</td>
              <td>{r.priority === "Urgent" ? <Badge tone="warn">{tl("Urgent")}</Badge> : tl("Normal")}</td>
              <td><Badge tone={TONE[r.status]}>{r.status}</Badge>{r.decidedAt && <div className="muted small">{date(r.decidedAt)}</div>}</td>
              <td>{r.engineeringChangeNumber ? `${r.engineeringChangeNumber} (${r.engineeringChangeStatus ? tl(words(r.engineeringChangeStatus)) : ""})` : ""}</td>
              <td className="actions">
                {canManage && r.status === "Draft" && <Button onClick={() => step(r, "submit")}>{tl("Submit")}</Button>}
                {canApprove && r.status === "Submitted" && <>
                  <input aria-label={tl("Decision note")} placeholder={tl("Note / reason")} value={note[r.id] ?? ""} maxLength={500} onChange={(e) => setNote({ ...note, [r.id]: e.target.value })} />
                  <Button variant="primary" onClick={() => step(r, "accept", { note: note[r.id] || null })}>{tl("Accept")}</Button>
                  <Button variant="danger" disabled={!note[r.id]?.trim()} onClick={() => step(r, "reject", { reason: note[r.id] })}>{tl("Reject")}</Button></>}
                {canManage && (r.status === "Draft" || r.status === "Submitted") && !canApprove &&
                  <input aria-label={tl("Cancel reason")} placeholder={tl("Reason")} value={note[r.id] ?? ""} maxLength={500} onChange={(e) => setNote({ ...note, [r.id]: e.target.value })} />}
                {canManage && (r.status === "Draft" || r.status === "Submitted") &&
                  <Button variant="ghost" disabled={!note[r.id]?.trim()} onClick={() => step(r, "cancel", { reason: note[r.id] })}>{tl("Cancel")}</Button>}
                {canManage && r.status === "Accepted" && <>
                  <select aria-label={tl("Change order")} value={link[r.id] ?? ""} onChange={(e) => setLink({ ...link, [r.id]: e.target.value })}>
                    <option value="">{tl("Link ECO…")}</option>
                    {(ecos.data ?? []).filter((e) => itemBoms(r.itemId).some((b) => b.id === e.bomId) && e.status !== "Rejected" && e.status !== "Cancelled")
                      .map((e) => <option key={e.id} value={e.id}>{e.number ?? tl("draft")} · {e.title}</option>)}</select>
                  <Button disabled={!link[r.id]} onClick={() => step(r, "link", { engineeringChangeId: link[r.id] })}>{tl("Link")}</Button></>}
              </td>
            </tr>))}</tbody>
        </table></div></div>
      )}
    </>
  );
}
