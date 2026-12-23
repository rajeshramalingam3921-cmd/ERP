"use client";
import Link from "@/components/Link";
import { useParams, useRouter } from "next/navigation";
import { useState } from "react";
import { useCompany } from "@/lib/company";
import { date, money, qtyFmt, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { Requisition } from "@/lib/types";
import { QUOTATION_STATUS, type QuotationComparison, type SupplierQuotation } from "@/lib/p9AccountingTypes";
import { Alert, Badge, Button, Empty, Field, Loading, Modal, PageHeader } from "@/components/ui";
import { docAction } from "@/components/purchasing";

export default function QuotationComparisonPage() {
  const { requisitionId } = useParams<{ requisitionId: string }>();
  const c = useCompany();
  const router = useRouter();
  const { data, error, loading, reload } = useApi<QuotationComparison>(`${c.base}/supplier-quotations/comparison/${requisitionId}`);
  const { data: req } = useApi<Requisition>(`${c.base}/purchase-requisitions/${requisitionId}`);
  const [selecting, setSelecting] = useState<string | null>(null);
  const [orderDate, setOrderDate] = useState(todayIso());
  const act = useAction();
  if (loading && !data) return <Loading />;
  if (error || !data) return <Alert>{error ?? "Requisition not found."}</Alert>;
  const can = c.has("purchase.create");
  const anySelected = data.quotations.some((q) => q.status === "Selected");
  const select = () => act.run(async () => {
    const q = await docAction<SupplierQuotation>(`${c.base}/supplier-quotations/${selecting}/select`, { orderDate });
    setSelecting(null);
    if (q.purchaseOrderId) router.push(`${c.path}/purchase-orders/${q.purchaseOrderId}`); else void reload();
  });
  return (
    <>
      <PageHeader title={`Quotation comparison · ${data.requisitionNumber ?? ""}`}
        subtitle={<>Requisition <Link href={`${c.path}/purchase-requisitions/${data.requisitionId}`}>{data.requisitionNumber}</Link> · lowest rate per line and lowest total are highlighted</>}
        actions={can && req?.status === "Approved" && !anySelected && <Button variant="primary" onClick={() => router.push(`${c.path}/supplier-quotations/new?requisition=${data.requisitionId}`)}>Record quotation</Button>} />
      <Alert>{act.error}</Alert>
      {data.quotations.length === 0 ? <div className="card"><Empty title="No quotations recorded for this requisition yet." /></div> :
        <div className="card"><div className="table-wrap"><table className="comparison-table">
          <thead>
            <tr><th>#</th><th>Item</th><th className="num">Qty</th><th className="num">Est. rate</th>
              {data.quotations.map((q) => <th key={q.quotationId} className="num">
                <Link href={`${c.path}/supplier-quotations/${q.quotationId}`}>{q.supplierName}</Link>
                <div className="small muted">{q.number} · valid to {date(q.validUntil)}</div>
                <div><Badge tone={QUOTATION_STATUS[q.status].tone}>{QUOTATION_STATUS[q.status].label}</Badge>{q.isExpired && q.status === "Received" && <> <Badge tone="warn">Expired</Badge></>}</div>
              </th>)}</tr>
          </thead>
          <tbody>{data.rows.map((r) => (
            <tr key={r.requisitionLineId}><td className="muted">{r.lineNo}</td><td>{r.description}</td><td className="num">{qtyFmt(r.quantity)} {r.uom}</td><td className="num">{money(r.estimatedRate)}</td>
              {data.quotations.map((q) => {
                const cell = r.cells.find((x) => x.quotationId === q.quotationId);
                return <td key={q.quotationId} className="num" data-lowest={cell?.isLowest ? "true" : undefined}
                  style={cell?.isLowest ? { background: "var(--good-bg, #e7f6ec)", fontWeight: 600 } : undefined}>
                  {cell ? <>{money(cell.rate)}<div className="small muted">{qtyFmt(cell.quantity)} · GST {cell.gstRate}% · {cell.deliveryDays} days</div></> : <span className="muted">not quoted</span>}
                </td>;
              })}</tr>
          ))}</tbody>
          <tfoot>
            <tr><td colSpan={4}>Taxable value</td>{data.quotations.map((q) => <td key={q.quotationId} className="num">{money(q.taxableAmount)}</td>)}</tr>
            <tr><td colSpan={4}>GST</td>{data.quotations.map((q) => <td key={q.quotationId} className="num">{money(q.taxAmount)}</td>)}</tr>
            <tr><td colSpan={4}>Total</td>{data.quotations.map((q) => <td key={q.quotationId} className="num" data-lowest-total={q.isLowestTotal ? "true" : undefined}
              style={q.isLowestTotal ? { background: "var(--good-bg, #e7f6ec)" } : undefined}><strong>{money(q.totalAmount)}</strong>{q.isLowestTotal && <div><Badge tone="good">Lowest</Badge></div>}
              {!q.coversAllLines && <div className="small muted">{q.linesQuoted} of {data.rows.length} lines</div>}</td>)}</tr>
            <tr><td colSpan={4}>Longest delivery</td>{data.quotations.map((q) => <td key={q.quotationId} className="num">{q.maxDeliveryDays} days</td>)}</tr>
            {can && <tr><td colSpan={4}></td>{data.quotations.map((q) => <td key={q.quotationId} className="num">
              {q.status === "Received" && !q.isExpired && !anySelected && req?.status === "Approved" && <Button variant="primary" onClick={() => setSelecting(q.quotationId)}>Select</Button>}
            </td>)}</tr>}
          </tfoot>
        </table></div></div>}
      <Modal title="Select quotation" open={!!selecting} onClose={() => setSelecting(null)}
        footer={<><Button onClick={() => setSelecting(null)}>Back</Button><Button variant="primary" busy={act.busy} onClick={() => void select()}>Create draft PO</Button></>}>
        <p className="muted" style={{ marginTop: 0 }}>A draft purchase order is created at this supplier&apos;s rates and the other quotations are marked not selected. The order then goes through normal purchase-order approval.</p>
        <Field label="Order date"><input type="date" value={orderDate} onChange={(e) => setOrderDate(e.target.value)} /></Field>
      </Modal>
    </>
  );
}
