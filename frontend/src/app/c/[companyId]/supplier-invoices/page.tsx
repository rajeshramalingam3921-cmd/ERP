"use client";
import Link from "@/components/Link";
import { useRouter } from "next/navigation";
import { Suspense, useEffect, useState } from "react";
import { useSearchParams } from "next/navigation";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money, todayIso } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { Paged, SupplierInvoice } from "@/lib/types";
import { Alert, Button, Empty, Field, Loading, PageHeader, Pagination, StatusBadge } from "@/components/ui";
import { MatchBadge, useSuppliers } from "@/components/purchasing";
import { useT } from "@/lib/i18n";

function InvoiceList() {
  const tl = useT();
  const c = useCompany();
  const router = useRouter();
  const sp = useSearchParams();
  const { suppliers } = useSuppliers(true);
  const [status, setStatus] = useState(sp.get("status") ?? "");
  const [supplierId, setSupplierId] = useState("");
  const [openOnly, setOpenOnly] = useState(false);
  const [search, setSearch] = useState("");
  const [page, setPage] = useState(1);
  useEffect(() => setPage(1), [status, supplierId, openOnly, search]);
  const { data, error, loading } = useApi<Paged<SupplierInvoice>>(`${c.base}/supplier-invoices${qs({ status, supplierId, openOnly: openOnly || undefined, search, page, pageSize: 25 })}`);
  const today = todayIso();
  return (
    <>
      <PageHeader title="Supplier invoices" subtitle="Bills from suppliers, matched to purchase orders and receipts."
        actions={c.has("purchase.invoice") && <Button variant="primary" onClick={() => router.push(`${c.path}/supplier-invoices/new`)}>{tl("Record invoice")}</Button>} />
      <div className="filters">
        <Field label="Search"><input type="search" placeholder={tl("Bill or PI number")} value={search} onChange={(e) => setSearch(e.target.value)} /></Field>
        <Field label="Supplier"><select value={supplierId} onChange={(e) => setSupplierId(e.target.value)}><option value="">{tl("All")}</option>{suppliers.map((s) => <option key={s.id} value={s.id}>{s.name}</option>)}</select></Field>
        <Field label="Status"><select value={status} onChange={(e) => setStatus(e.target.value)}><option value="">{tl("All")}</option><option value="Draft">{tl("Draft")}</option><option value="PendingApproval">{tl("Pending approval")}</option><option value="Posted">{tl("Posted")}</option><option value="Cancelled">{tl("Cancelled")}</option></select></Field>
        <label className="check field"><input type="checkbox" checked={openOnly} onChange={(e) => setOpenOnly(e.target.checked)} />{" "}{tl("Unpaid only")}</label>
      </div>
      <Alert>{error}</Alert>
      <div className="card">
        {loading && !data ? <Loading /> : !data || data.items.length === 0 ? <Empty title="No supplier invoices found." /> : <>
          <div className="table-wrap"><table>
            <thead><tr><th>{tl("Posting date")}</th><th>{tl("Number")}</th><th>{tl("Supplier")}</th><th>{tl("Bill no.")}</th><th>{tl("Match")}</th><th>{tl("Status")}</th><th>{tl("Due")}</th><th className="num">{tl("Total")}</th><th className="num">{tl("Outstanding")}</th></tr></thead>
            <tbody>{data.items.map((i) => (
              <tr key={i.id} className="clickable" onClick={() => router.push(`${c.path}/supplier-invoices/${i.id}`)}>
                <td>{date(i.postingDate)}</td>
                <td className="mono"><Link href={`${c.path}/supplier-invoices/${i.id}`} onClick={(e) => e.stopPropagation()}>{i.number}</Link></td>
                <td>{i.supplierName}</td><td className="mono">{i.supplierInvoiceNumber}</td>
                <td><MatchBadge status={i.matchStatus} /></td><td><StatusBadge status={i.status} /></td>
                <td className={i.outstanding > 0 && i.dueDate < today ? "neg" : ""}>{date(i.dueDate)}</td>
                <td className="num">{money(i.totalAmount)}</td><td className="num">{i.status === "Posted" ? money(i.outstanding) : ""}</td>
              </tr>
            ))}</tbody>
          </table></div>
          <Pagination page={data.page} pageSize={data.pageSize} total={data.total} onPage={setPage} />
        </>}
      </div>
    </>
  );
}

export default function SupplierInvoicesPage() { return <Suspense fallback={<Loading />}><InvoiceList /></Suspense>; }
