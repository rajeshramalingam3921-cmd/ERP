"use client";
import Link from "@/components/Link";
import { Suspense, useState } from "react";
import { useSearchParams } from "next/navigation";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money, moneyOrBlank } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import { useReportParams } from "@/lib/useReportParams";
import type { SupplierLedger } from "@/lib/types";
import { Alert, Button, Empty, Field, Loading, PageHeader } from "@/components/ui";
import { SupplierSelect, useSuppliers } from "@/components/purchasing";
import { ExportButtons } from "@/components/ExportButtons";
import { usePrintInEnglish, useT } from "@/lib/i18n";

const SOURCE_PATH: Record<string, string> = { SupplierInvoice: "supplier-invoices", SupplierPayment: "supplier-payments", GoodsReceipt: "goods-receipts", SupplierDebitNote: "supplier-debit-notes" };

function Ledger() {
  const tl = useT();
  usePrintInEnglish();
  const c = useCompany();
  const p = useReportParams();
  const { suppliers } = useSuppliers(true);
  const [supplierId, setSupplierId] = useState(useSearchParams().get("supplier") ?? "");
  const { data, error, loading } = useApi<SupplierLedger>(supplierId ? `${c.base}/reports/purchasing/supplier-ledger/${supplierId}${qs({ from: p.from, to: p.to })}` : null);
  return (
    <>
      <PageHeader title="Supplier ledger" subtitle="Statement of account: amounts owed are positive." />
      <div className="filters no-print">
        <SupplierSelect value={supplierId} onChange={setSupplierId} suppliers={suppliers} />
        <Field label="From"><input type="date" value={p.from} onChange={(e) => p.set({ from: e.target.value })} /></Field>
        <Field label="To"><input type="date" value={p.to} onChange={(e) => p.set({ to: e.target.value })} /></Field>
        <ExportButtons path={`${c.base}/reports/purchasing/supplier-ledger/${supplierId}${qs({ from: p.from, to: p.to })}`} name="supplier-ledger" disabled={!supplierId} />
        <Button onClick={() => window.print()}>{tl("Print / PDF")}</Button>
      </div>
      <Alert>{error}</Alert>
      {!supplierId ? <Empty title="Choose a supplier." /> : loading && !data ? <Loading /> : data && (
        <div className="card">
          <div className="card-head"><h2>{data.name} <span className="muted mono small">{data.code}</span></h2></div>
          <div className="table-wrap"><table>
            <thead><tr><th>{tl("Date")}</th><th>{tl("Voucher")}</th><th>{tl("Particulars")}</th><th className="num">{tl("Debit (paid)")}</th><th className="num">{tl("Credit (billed)")}</th><th className="num">{tl("Balance")}</th></tr></thead>
            <tbody>
              <tr><td>{date(data.from)}</td><td /><td><em>{tl("Opening balance")}</em></td><td /><td /><td className="num">{money(data.openingBalance)}</td></tr>
              {data.entries.map((e, i) => (
                <tr key={`${e.journalId}-${i}`}>
                  <td>{date(e.date)}</td>
                  <td className="mono">{SOURCE_PATH[e.sourceType] && e.sourceId ? <Link href={`${c.path}/${SOURCE_PATH[e.sourceType]}/${e.sourceId}`}>{e.number}</Link>
                    : c.has("journal.view") ? <Link href={`${c.path}/journals/${e.journalId}`}>{e.number}</Link> : e.number}</td>
                  <td>{e.narration}{e.description && <span className="muted"> · {e.description}</span>}</td>
                  <td className="num">{moneyOrBlank(e.debit)}</td><td className="num">{moneyOrBlank(e.credit)}</td><td className="num">{money(e.balance)}</td>
                </tr>
              ))}
            </tbody>
            <tfoot><tr><td colSpan={3}>{tl("Closing balance")}</td><td className="num">{money(data.totalDebit)}</td><td className="num">{money(data.totalCredit)}</td><td className="num"><strong>{money(data.closingBalance)}</strong></td></tr></tfoot>
          </table></div>
        </div>
      )}
    </>
  );
}
export default function SupplierLedgerPage() { return <Suspense fallback={<Loading />}><Ledger /></Suspense>; }
