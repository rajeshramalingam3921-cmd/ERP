"use client";
import { useState } from "react";
import { api, qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { Item, Paged } from "@/lib/types";
import type { Design, DesignStatus } from "@/lib/phase3bTypes";
import { Alert, Badge, Button, Empty, Field, Loading, PageHeader } from "@/components/ui";
import { useT } from "@/lib/i18n";

type DocRef = { id: string; docNumber: string; title: string; accessScope: string };
const TONE: Record<DesignStatus, "neutral" | "info" | "good"> = { InDesign: "neutral", UnderReview: "info", Released: "good", Obsolete: "neutral" };
const LABEL: Record<DesignStatus, string> = { InDesign: "In design", UnderReview: "Under review", Released: "Released", Obsolete: "Obsolete" };

/** 15 Product design records: a product's design by revision, released by a second person; a release makes the earlier one obsolete. */
export default function DesignsPage() {
  const tl = useT();
  const c = useCompany();
  const [itemId, setItemId] = useState("");
  const list = useApi<Design[]>(`${c.base}/engineering-changes/designs${qs({ itemId: itemId || undefined })}`);
  const items = useApi<Paged<Item>>(`${c.base}/items?type=Stock&pageSize=200`);
  const canManage = c.has("plm.manage");
  const canApprove = c.has("plm.approve");
  const docs = useApi<DocRef[]>(canManage && c.has("documents.view") ? `${c.base}/documents` : null);
  const act = useAction();
  const [f, setF] = useState<{ id: string | null; itemId: string; title: string; specification: string; documentIds: string[] } | null>(null);
  const [note, setNote] = useState<Record<string, string>>({});

  const save = () => f && void act.run(async () => {
    await api(`${c.base}/engineering-changes/designs${f.id ? `/${f.id}` : ""}`, { method: f.id ? "PUT" : "POST",
      body: { itemId: f.itemId, title: f.title, specification: f.specification || null, documentIds: f.documentIds } });
    setF(null); list.reload();
  });
  const step = (d: Design, action: string, body?: object) => void act.run(async () => {
    await api(`${c.base}/engineering-changes/designs/${d.id}/${action}`, { method: "POST", body });
    list.reload();
  });
  const companyDocs = (docs.data ?? []).filter((d) => d.accessScope === "Company");

  return (
    <>
      <PageHeader title="Product designs" subtitle="Design revisions with specification and linked drawings"
        actions={canManage && !f ? <Button variant="primary" onClick={() => setF({ id: null, itemId: itemId, title: "", specification: "", documentIds: [] })}>{tl("New design / revision")}</Button> : undefined} />
      <p className="muted small">{tl("Each product has numbered design revisions. A revision is sent for review and released by a PLM approver who did not submit it; releasing it makes the earlier released revision obsolete. A released design is never edited — start the next revision instead. Only company-wide documents can be linked.")}</p>
      {f && (
        <div className="card"><div className="card-body"><div className="form-grid">
          <Field label="Product" required><select aria-label={tl("Design product")} value={f.itemId} disabled={!!f.id} onChange={(e) => setF({ ...f, itemId: e.target.value })}>
            <option value="">{tl("Choose…")}</option>{(items.data?.items ?? []).map((i) => <option key={i.id} value={i.id}>{i.code} · {i.name}</option>)}</select></Field>
          <Field label="Title" required><input aria-label={tl("Design title")} value={f.title} maxLength={200} onChange={(e) => setF({ ...f, title: e.target.value })} /></Field>
          <Field label="Specification" wide><textarea aria-label={tl("Specification")} rows={4} value={f.specification} maxLength={4000} onChange={(e) => setF({ ...f, specification: e.target.value })} /></Field>
          <Field label="Linked documents" wide hint={docs.data ? undefined : tl("Needs access to the document library.")}>
            <select aria-label={tl("Linked documents")} multiple size={Math.min(6, Math.max(2, companyDocs.length))} value={f.documentIds}
              onChange={(e) => setF({ ...f, documentIds: Array.from(e.target.selectedOptions).map((o) => o.value) })}>
              {companyDocs.map((d) => <option key={d.id} value={d.id}>{d.docNumber} · {d.title}</option>)}</select></Field>
        </div>
          <Button variant="primary" busy={act.busy} disabled={!f.itemId || !f.title.trim()} onClick={save}>{tl("Save")}</Button>
          <Button variant="ghost" onClick={() => setF(null)}>{tl("Close")}</Button>
        </div></div>
      )}
      <div className="filters"><select aria-label={tl("Product filter")} value={itemId} onChange={(e) => setItemId(e.target.value)}>
        <option value="">{tl("All products")}</option>{(items.data?.items ?? []).map((i) => <option key={i.id} value={i.id}>{i.code} · {i.name}</option>)}</select></div>
      <Alert>{act.error ?? list.error}</Alert>
      {list.loading && !list.data ? <Loading /> : !list.data?.length ? <Empty title="No design records." /> : (
        <div className="card"><div className="table-wrap"><table data-testid="designs">
          <thead><tr><th>{tl("Product")}</th><th className="num">{tl("Rev")}</th><th>{tl("Title")}</th><th>{tl("Documents")}</th><th>{tl("Status")}</th><th>{tl("Actions")}</th></tr></thead>
          <tbody>{list.data.map((d) => (
            <tr key={d.id}>
              <td>{d.itemCode} · {d.itemName}</td><td className="num">{d.revision}</td>
              <td>{d.title}{d.specification && <div className="muted small">{d.specification}</div>}{d.reviewNote && <div className="small">{tl("Review: {reviewNote}", { reviewNote: d.reviewNote })}</div>}</td>
              <td className="small">{d.documents.map((x) => `${x.docNumber} v${x.currentVersionNo}`).join(", ")}</td>
              <td><Badge tone={TONE[d.status]}>{LABEL[d.status]}</Badge>{d.releasedAt && <div className="muted small">{date(d.releasedAt)}</div>}</td>
              <td className="actions">
                {canManage && d.status === "InDesign" && <>
                  <Button variant="ghost" onClick={() => setF({ id: d.id, itemId: d.itemId, title: d.title, specification: d.specification ?? "", documentIds: d.documents.map((x) => x.id) })}>{tl("Edit")}</Button>
                  <Button onClick={() => step(d, "submit")}>{tl("Send for review")}</Button></>}
                {canApprove && d.status === "UnderReview" && <>
                  <input aria-label={tl("Review note")} placeholder={tl("Note / what must change")} value={note[d.id] ?? ""} maxLength={500} onChange={(e) => setNote({ ...note, [d.id]: e.target.value })} />
                  <Button variant="primary" onClick={() => step(d, "release", { note: note[d.id] || null })}>{tl("Release")}</Button>
                  <Button variant="danger" disabled={!note[d.id]?.trim()} onClick={() => step(d, "return", { reason: note[d.id] })}>{tl("Return")}</Button></>}
              </td>
            </tr>))}</tbody>
        </table></div></div>
      )}
    </>
  );
}
