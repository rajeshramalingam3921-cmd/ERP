"use client";
import Link from "@/components/Link";
import { useState } from "react";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money, qtyFmt, todayIso } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { PendingOrders } from "@/lib/types";
import { Alert, Button, Empty, Loading, PageHeader } from "@/components/ui";
import { CustomerSelect, useCustomers } from "@/components/sales";
import { ExportButtons } from "@/components/ExportButtons";
import { useT } from "@/lib/i18n";

export default function PendingOrdersPage() {
  const tl = useT();
  const c = useCompany();
  const { customers } = useCustomers(true);
  const [customerId, setCustomerId] = useState("");
  const { data, error, loading } = useApi<PendingOrders>(`${c.base}/reports/sales/pending-orders${qs({ customerId })}`);
  const today = todayIso();
  return (
    <>
      <PageHeader title="Pending sales orders" subtitle="Approved order lines still to be delivered or invoiced." />
      <div className="filters no-print">
        <CustomerSelect value={customerId} onChange={setCustomerId} customers={customers} allowAll />
        <ExportButtons path={`${c.base}/reports/sales/pending-orders${qs({ customerId })}`} name="pending-sales-orders" />
        <Button onClick={() => window.print()}>{tl("Print / PDF")}</Button>
      </div>
      <Alert>{error}</Alert>
      {loading && !data ? <Loading /> : data && <div className="card">
        {data.rows.length === 0 ? <Empty title="Nothing pending." /> : <div className="table-wrap"><table>
          <thead><tr><th>{tl("Order")}</th><th>{tl("Date")}</th><th>{tl("Expected")}</th><th>{tl("Customer")}</th><th>#</th><th>{tl("Item")}</th><th className="num">{tl("Ordered")}</th><th className="num">{tl("Delivered")}</th><th className="num">{tl("Invoiced")}</th>
            <th className="num">{tl("To deliver")}</th><th className="num">{tl("Delivered, not billed")}</th><th className="num">{tl("Value to deliver")}</th><th className="num">{tl("Value to bill")}</th></tr></thead>
          <tbody>{data.rows.map((r) => (
            <tr key={`${r.salesOrderId}-${r.lineNo}`}>
              <td className="mono"><Link href={`${c.path}/sales-orders/${r.salesOrderId}`}>{r.orderNumber}</Link></td><td>{date(r.orderDate)}</td>
              <td className={r.expectedDeliveryDate && r.expectedDeliveryDate < today && r.pendingDelivery > 0 ? "neg" : ""}>{date(r.expectedDeliveryDate)}</td>
              <td>{r.customerName}</td><td className="muted">{r.lineNo}</td><td>{r.description}</td>
              <td className="num">{qtyFmt(r.orderedQuantity)} {r.uom}</td><td className="num">{qtyFmt(r.deliveredQuantity)}</td><td className="num">{qtyFmt(r.invoicedQuantity)}</td>
              <td className="num">{r.pendingDelivery ? qtyFmt(r.pendingDelivery) : ""}</td><td className="num">{r.deliveredNotInvoiced ? qtyFmt(r.deliveredNotInvoiced) : ""}</td>
              <td className="num">{money(r.pendingDeliveryValue)}</td><td className="num">{money(r.pendingInvoiceValue)}</td>
            </tr>
          ))}</tbody>
          <tfoot><tr><td colSpan={11}>{tl("Total")}</td><td className="num">{money(data.totalPendingDeliveryValue)}</td><td className="num">{money(data.totalPendingInvoiceValue)}</td></tr></tfoot>
        </table></div>}
        <div className="card-body muted small">{tl("Values are at the order price including GST. “Value to bill” covers all quantity not yet invoiced, delivered or not.")}</div>
      </div>}
    </>
  );
}
