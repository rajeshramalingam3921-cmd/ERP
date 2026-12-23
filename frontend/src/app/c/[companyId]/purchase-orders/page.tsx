"use client";
import Link from "@/components/Link";
import { useRouter } from "next/navigation";
import { useEffect, useState } from "react";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { Paged, PurchaseOrder } from "@/lib/types";
import { Alert, Button, Empty, Field, Loading, PageHeader, Pagination, StatusBadge } from "@/components/ui";
import { useSuppliers } from "@/components/purchasing";
import { useT } from "@/lib/i18n";

const STATUSES = ["Draft", "PendingApproval", "Approved", "Closed", "Cancelled"];
const receiptProgress = (p: PurchaseOrder) => {
  const ordered = p.lines.reduce((a, l) => a + l.quantity, 0), received = p.lines.reduce((a, l) => a + l.receivedQuantity, 0);
  return ordered ? Math.round((received / ordered) * 100) : 0;
};

export default function PurchaseOrderList() {
  const tl = useT();
  const c = useCompany();
  const router = useRouter();
  const { suppliers } = useSuppliers(true);
  const [status, setStatus] = useState("");
  const [supplierId, setSupplierId] = useState("");
  const [search, setSearch] = useState("");
  const [page, setPage] = useState(1);
  useEffect(() => setPage(1), [status, supplierId, search]);
  const { data, error, loading } = useApi<Paged<PurchaseOrder>>(`${c.base}/purchase-orders${qs({ status, supplierId, search, page, pageSize: 25 })}`);
  return (
    <>
      <PageHeader title="Purchase orders" subtitle="Approved orders can be received and invoiced."
        actions={c.has("purchase.create") && <Button variant="primary" onClick={() => router.push(`${c.path}/purchase-orders/new`)}>{tl("New purchase order")}</Button>} />
      <div className="filters">
        <Field label="PO number"><input type="search" value={search} onChange={(e) => setSearch(e.target.value)} /></Field>
        <Field label="Supplier"><select value={supplierId} onChange={(e) => setSupplierId(e.target.value)}><option value="">{tl("All")}</option>{suppliers.map((s) => <option key={s.id} value={s.id}>{s.name}</option>)}</select></Field>
        <Field label="Status"><select value={status} onChange={(e) => setStatus(e.target.value)}><option value="">{tl("All")}</option>{STATUSES.map((s) => <option key={s} value={s}>{tl(s.replace("PendingApproval", "Pending approval"))}</option>)}</select></Field>
      </div>
      <Alert>{error}</Alert>
      <div className="card">
        {loading && !data ? <Loading /> : !data || data.items.length === 0 ? <Empty title="No purchase orders found." /> : <>
          <div className="table-wrap"><table>
            <thead><tr><th>{tl("Date")}</th><th>{tl("Number")}</th><th>{tl("Supplier")}</th><th>{tl("Status")}</th><th className="num">{tl("Received")}</th><th className="num">{tl("Total")}</th></tr></thead>
            <tbody>{data.items.map((p) => (
              <tr key={p.id} className="clickable" onClick={() => router.push(`${c.path}/purchase-orders/${p.id}`)}>
                <td>{date(p.orderDate)}</td>
                <td className="mono"><Link href={`${c.path}/purchase-orders/${p.id}`} onClick={(e) => e.stopPropagation()}>{p.number}</Link></td>
                <td>{p.supplierName}</td>
                <td><StatusBadge status={p.status} /></td>
                <td className="num">{p.status === "Approved" || p.status === "Closed" ? `${receiptProgress(p)}%` : ""}</td>
                <td className="num">{money(p.totalAmount)}</td>
              </tr>
            ))}</tbody>
          </table></div>
          <Pagination page={data.page} pageSize={data.pageSize} total={data.total} onPage={setPage} />
        </>}
      </div>
    </>
  );
}
