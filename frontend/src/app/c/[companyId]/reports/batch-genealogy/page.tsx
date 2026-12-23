"use client";
import Link from "@/components/Link";
import { Suspense, useState } from "react";
import { useRouter, useSearchParams } from "next/navigation";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, qtyFmt } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import { SOURCE_LABEL, type GenealogyNode, type GenealogyReport } from "@/lib/mfgReportTypes";
import { Alert, Badge, Button, Field, Loading, PageHeader } from "@/components/ui";
import { ExportButtons } from "@/components/ExportButtons";
import { ItemSelect, useItems } from "@/components/inventory";
import { useT, rich } from "@/lib/i18n";

function Genealogy() {
  const tl = useT();
  const c = useCompany();
  const router = useRouter();
  const sp = useSearchParams();
  const itemId = sp.get("itemId") ?? "";
  const batchNo = sp.get("batchNo") ?? "";
  const direction = sp.get("direction") === "Forward" ? "Forward" : "Backward";
  const [form, setForm] = useState({ itemId, batchNo, direction });
  const { items } = useItems(true);
  const query = qs({ itemId, batchNo, direction });
  const { data, error, loading } = useApi<GenealogyReport>(itemId && batchNo.trim() ? `${c.base}/reports/batch-genealogy${query}` : null);
  const go = (p: { itemId: string; batchNo: string; direction: string }) => {
    setForm(p);
    router.replace(`${c.path}/reports/batch-genealogy${qs(p)}`);
  };
  const byKey = new Map((data?.nodes ?? []).map((n) => [n.key, n]));
  const label = (k: string) => { const n = byKey.get(k); return n ? `${n.itemCode} / ${n.batchNo ?? tl("no batch")}` : k; };
  const levels = [...new Set((data?.nodes ?? []).map((n) => n.level))].sort((a, b) => a - b);
  const docHref = (e: GenealogyNode["events"][number]) =>
    e.sourceType === "ProductionIssue" || e.sourceType === "ProductionReceipt" ? `${c.path}/production-orders/${e.sourceId}`
      : e.sourceType === "GoodsReceipt" ? `${c.path}/goods-receipts/${e.sourceId}`
        : e.sourceType === "Delivery" ? `${c.path}/deliveries/${e.sourceId}`
          : e.sourceType === "StockAdjustment" ? `${c.path}/stock-adjustments/${e.sourceId}` : null;

  return (
    <>
      <PageHeader title="Batch genealogy" subtitle="Where a batch came from (components and suppliers) or where it went (finished batches and customers), from the stock ledger" />
      <div className="card no-print"><div className="card-body">
        <form className="row wrap gap-sm" onSubmit={(e) => { e.preventDefault(); go(form); }}>
          <Field label="Item"><ItemSelect ariaLabel={tl("Item")} value={form.itemId} items={items} filter={(i) => i.trackBatch} onChange={(i) => setForm({ ...form, itemId: i?.id ?? "" })} /></Field>
          <Field label="Batch"><input aria-label={tl("Batch")} value={form.batchNo} maxLength={40} onChange={(e) => setForm({ ...form, batchNo: e.target.value })} /></Field>
          <Field label="Direction">
            <select aria-label={tl("Direction")} value={form.direction} onChange={(e) => setForm({ ...form, direction: e.target.value as typeof direction })}>
              <option value="Backward">{tl("Backward — where it came from")}</option><option value="Forward">{tl("Forward — where it went")}</option>
            </select>
          </Field>
          <div className="row gap-sm" style={{ alignItems: "flex-end" }}><Button variant="primary" type="submit" disabled={!form.itemId || !form.batchNo.trim()}>{tl("Trace")}</Button></div>
        </form>
        <p className="muted small">{tl("Only batch-tracked items can be traced. Components without batch numbers are shown as the end of a chain. Cancelled documents are left out.")}</p>
      </div></div>
      <Alert>{error}</Alert>
      {loading && !data ? <Loading /> : data && (
        <>
          <div className="row wrap gap-sm no-print"><ExportButtons path={`${c.base}/reports/batch-genealogy${query}`} name={`batch-genealogy-${data.itemCode}-${data.batchNo}`} /></div>
          {data.truncated && <Alert kind="warning">{tl("The chain is longer than this report shows; trace a batch further down the list to continue.")}</Alert>}
          <div className="card" aria-label={tl("Production links")}><div className="card-head"><h2>{tl("Production orders in the chain")}</h2></div>
            <div className="table-wrap"><table>
              <thead><tr><th>{tl("Order")}</th><th>{tl("Date")}</th><th>{tl("Component (item / batch)")}</th><th className="num">{tl("Used")}</th><th>{tl("Produced (item / batch)")}</th><th className="num">{tl("Produced qty")}</th></tr></thead>
              <tbody>{data.links.length === 0 ? <tr><td colSpan={6} className="muted">{data.direction === "Backward" ? tl("This batch was not produced here (bought, opening stock or received otherwise).") : tl("This batch has not been used in production.")}</td></tr>
                : data.links.map((l, i) => (
                  <tr key={i}><td className="mono"><Link href={`${c.path}/production-orders/${l.productionOrderId}`}>{l.orderNumber ?? "—"}</Link></td><td>{date(l.date)}</td>
                    <td>{label(l.fromKey)}</td><td className="num">{qtyFmt(l.componentQuantity)}</td><td>{label(l.toKey)}</td><td className="num">{qtyFmt(l.finishedQuantity)}</td></tr>))}</tbody>
            </table></div></div>
          {levels.map((lv) => (
            <div className="card" key={lv} aria-label={tl("Level {lv}", { lv })}>
              <div className="card-head"><h2>{lv === 0 ? tl("{itemCode} batch {batchNo}", { itemCode: data.itemCode, batchNo: data.batchNo }) : data.direction === "Backward" ? tl("Level {lv} — made from", { lv }) : tl("Level {lv} — went into", { lv })}</h2></div>
              <div className="card-body stack">
                {data.nodes.filter((n) => n.level === lv).map((n) => (
                  <div key={n.key} className="stack" data-testid="genealogy-node">
                    <div className="row wrap gap-sm">
                      <strong>{n.itemCode}</strong>{" "}· {n.itemName}{" "}· {rich(tl("batch {batchNo}"), { batchNo: <span className="mono">{n.batchNo ?? "—"}</span> })}
                      {!n.traced && <Badge>{tl("Not batch-tracked")}</Badge>}
                      {n.traced && <span className="muted small">{tl("in {quantityIn}", { quantityIn: qtyFmt(n.quantityIn) })}{" "}· {tl("out {quantityOut}", { quantityOut: qtyFmt(n.quantityOut) })}</span>}
                      {n.traced && lv > 0 && n.batchNo && <Button variant="ghost" onClick={() => go({ itemId: n.itemId, batchNo: n.batchNo!, direction: data.direction })}>{tl("Trace this batch")}</Button>}
                    </div>
                    {n.events.length > 0 && <div className="table-wrap"><table>
                      <thead><tr><th>{tl("Date")}</th><th>{tl("Document")}</th><th>{tl("Movement")}</th><th>{tl("Party")}</th><th className="num">{tl("Quantity")}</th></tr></thead>
                      <tbody>{n.events.map((e) => { const href = docHref(e); return (
                        <tr key={`${e.sourceType}-${e.sourceId}`}><td>{date(e.date)}</td>
                          <td className="mono">{href ? <Link href={href}>{e.number ?? "—"}</Link> : e.number ?? "—"}</td>
                          <td>{tl(SOURCE_LABEL[e.sourceType] ?? e.sourceType)}</td><td>{e.party ?? ""}</td>
                          <td className={`num ${e.quantity < 0 ? "text-bad" : ""}`}>{qtyFmt(e.quantity)}</td></tr>); })}</tbody>
                    </table></div>}
                  </div>))}
              </div>
            </div>))}
        </>
      )}
    </>
  );
}
export default function Page() { return <Suspense fallback={<Loading />}><Genealogy /></Suspense>; }
