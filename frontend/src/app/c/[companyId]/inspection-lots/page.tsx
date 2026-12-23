"use client";
import Link from "@/components/Link";
import { useRouter } from "next/navigation";
import { useState } from "react";
import { api, newIdempotencyKey, qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, qtyFmt, todayIso, words } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { GoodsReceipt, Paged } from "@/lib/types";
import type { ProductionOrder } from "@/lib/phase10Types";
import { LOT_STATUS, type InspectionLot } from "@/lib/enterpriseP4Types";
import { Alert, Badge, Button, Empty, Field, Loading, Modal, PageHeader, Pagination } from "@/components/ui";
import { useItems } from "@/components/inventory";
import { useT } from "@/lib/i18n";

const ORIGINS = [["Incoming", "Incoming (goods receipt)"], ["InProcess", "In process"], ["Final", "Final (production)"], ["Other", "Other"]] as const;

export default function InspectionLotsPage() {
  const tl = useT();
  const c = useCompany();
  const router = useRouter();
  const [status, setStatus] = useState("");
  const [page, setPage] = useState(1);
  const [form, setForm] = useState<{ origin: string; grn: string; order: string; itemId: string; branchId: string; qty: string; sample: string; date: string; notes: string } | null>(null);
  const { data, error, loading } = useApi<Paged<InspectionLot>>(`${c.base}/quality/lots${qs({ status, page, pageSize: 25 })}`);
  const { items } = useItems();
  const grns = useApi<Paged<GoodsReceipt>>(form?.origin === "Incoming" ? `${c.base}/goods-receipts${qs({ status: "Posted", pageSize: 100 })}` : null);
  const orders = useApi<Paged<ProductionOrder>>(form && (form.origin === "InProcess" || form.origin === "Final") ? `${c.base}/manufacturing/orders${qs({ pageSize: 100 })}` : null);
  const act = useAction();
  const can = c.has("quality.manage");
  const create = () => act.run(async () => {
    if (!form) return;
    const lot = await api<InspectionLot>(`${c.base}/quality/lots`, { method: "POST", headers: { "Idempotency-Key": newIdempotencyKey() }, body: {
      origin: form.origin, itemId: form.itemId, branchId: form.branchId || null, goodsReceiptId: form.origin === "Incoming" ? form.grn || null : null,
      productionOrderId: form.origin === "InProcess" || form.origin === "Final" ? form.order || null : null, quantity: Number(form.qty), sampleSize: Number(form.sample),
      inspectionDate: form.date, notes: form.notes || null } });
    router.push(`${c.path}/inspection-lots/${lot.id}`);
  });
  const f = form;
  const order = orders.data?.items.find((o) => o.id === f?.order);
  return (
    <>
      <PageHeader title="Inspection lots" subtitle="Inspect goods on receipt, during production and before dispatch, then record the usage decision."
        actions={can && <Button variant="primary" onClick={() => setForm({ origin: "Incoming", grn: "", order: "", itemId: "", branchId: c.branches[0]?.id ?? "", qty: "", sample: "", date: todayIso(), notes: "" })}>{tl("New inspection lot")}</Button>} />
      <div className="filters"><Field label="Status"><select aria-label={tl("Status")} value={status} onChange={(e) => { setStatus(e.target.value); setPage(1); }}><option value="">{tl("All")}</option>
        {Object.entries(LOT_STATUS).map(([k, v]) => <option key={k} value={k}>{tl(v.label)}</option>)}</select></Field></div>
      <Alert>{error}</Alert>
      <div className="card">
        {loading && !data ? <Loading /> : !data?.items.length ? <Empty title="No inspection lots yet." /> : <>
          <div className="table-wrap"><table>
            <thead><tr><th>{tl("Date")}</th><th>{tl("Lot")}</th><th>{tl("Origin")}</th><th>{tl("Source")}</th><th>{tl("Item")}</th><th className="num">{tl("Quantity")}</th><th className="num">{tl("Failed checks")}</th><th>{tl("Status")}</th></tr></thead>
            <tbody>{data.items.map((l) => (
              <tr key={l.id} className="clickable" onClick={() => router.push(`${c.path}/inspection-lots/${l.id}`)}>
                <td>{date(l.inspectionDate)}</td><td className="mono"><Link href={`${c.path}/inspection-lots/${l.id}`} onClick={(e) => e.stopPropagation()}>{l.number}</Link></td>
                <td>{tl(words(l.origin))}</td><td>{l.receiptNumber ?? l.productionOrderNumber ?? ""}</td><td><span className="mono">{l.itemCode}</span> · {l.itemName}</td>
                <td className="num">{qtyFmt(l.quantity)}</td><td className="num">{l.failed || ""}</td>
                <td><Badge tone={LOT_STATUS[l.status].tone}>{LOT_STATUS[l.status].label}</Badge></td>
              </tr>))}</tbody>
          </table></div>
          <Pagination page={data.page} pageSize={data.pageSize} total={data.total} onPage={setPage} />
        </>}
      </div>
      <Modal title="New inspection lot" open={f !== null} onClose={() => setForm(null)}
        footer={<><Button onClick={() => setForm(null)}>{tl("Cancel")}</Button><Button variant="primary" busy={act.busy} onClick={() => void create()}>{tl("Create lot")}</Button></>}>
        {f && <div className="stack">
          <Alert>{act.error}</Alert>
          <Field label="Origin"><select aria-label={tl("Origin")} value={f.origin} onChange={(e) => setForm({ ...f, origin: e.target.value })}>
            {ORIGINS.map(([k, v]) => <option key={k} value={k}>{tl(v)}</option>)}</select></Field>
          {f.origin === "Incoming" && <Field label="Goods receipt"><select aria-label={tl("Goods receipt")} value={f.grn} onChange={(e) => setForm({ ...f, grn: e.target.value })}>
            <option value="">{tl("Select…")}</option>{(grns.data?.items ?? []).map((g) => <option key={g.id} value={g.id}>{g.number} · {g.supplierName} · {date(g.receiptDate)}</option>)}</select></Field>}
          {(f.origin === "InProcess" || f.origin === "Final") && <Field label="Production order"><select aria-label={tl("Production order")} value={f.order}
            onChange={(e) => { const o = orders.data?.items.find((x) => x.id === e.target.value); setForm({ ...f, order: e.target.value, itemId: o?.finishedItemId ?? f.itemId }); }}>
            <option value="">{tl("Select…")}</option>{(orders.data?.items ?? []).filter((o) => o.status !== "Draft" && o.status !== "Cancelled").map((o) => <option key={o.id} value={o.id}>{o.number} · {o.finishedCode}</option>)}</select></Field>}
          {f.origin === "Other" && <Field label="Branch"><select aria-label={tl("Branch")} value={f.branchId} onChange={(e) => setForm({ ...f, branchId: e.target.value })}>
            {c.branches.map((b) => <option key={b.id} value={b.id}>{b.code} · {b.name}</option>)}</select></Field>}
          <Field label="Item"><select aria-label={tl("Item")} value={f.itemId} disabled={!!order} onChange={(e) => setForm({ ...f, itemId: e.target.value })}><option value="">{tl("Select item…")}</option>
            {items.map((i) => <option key={i.id} value={i.id}>{i.code} · {i.name}</option>)}</select></Field>
          <Field label="Lot quantity"><input inputMode="decimal" value={f.qty} onChange={(e) => setForm({ ...f, qty: e.target.value })} /></Field>
          <Field label="Sample size"><input inputMode="decimal" value={f.sample} onChange={(e) => setForm({ ...f, sample: e.target.value })} /></Field>
          <Field label="Inspection date"><input type="date" value={f.date} onChange={(e) => setForm({ ...f, date: e.target.value })} /></Field>
          <Field label="Notes"><input value={f.notes} maxLength={1000} onChange={(e) => setForm({ ...f, notes: e.target.value })} /></Field>
          <p className="small muted">{tl("The checks come from the item's inspection plan.")}</p>
        </div>}
      </Modal>
    </>
  );
}
