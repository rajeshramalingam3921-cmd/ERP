"use client";
import Link from "@/components/Link";
import { useRouter, useSearchParams } from "next/navigation";
import { Suspense } from "react";
import { useCompany } from "@/lib/company";
import { date, money } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { SupplierInvoice } from "@/lib/types";
import { Alert, Empty, Loading, PageHeader } from "@/components/ui";
import { SupplierDebitNoteForm } from "@/components/AccountingDocForms";
import { rich, useT } from "@/lib/i18n";

function NewNote() {
  const tl = useT();
  const c = useCompany();
  const router = useRouter();
  const invoiceId = useSearchParams().get("invoice");
  const { data: inv, error, loading } = useApi<SupplierInvoice>(invoiceId ? `${c.base}/supplier-invoices/${invoiceId}` : null);
  if (!invoiceId) return <><PageHeader title="New debit note" />
    <Empty title="Open a posted supplier invoice and choose “Debit note / return”."><Link href={`${c.path}/supplier-invoices?status=Posted`}>{tl("Posted supplier invoices")}</Link></Empty></>;
  if (loading) return <Loading />;
  if (error || !inv) return <Alert>{error ?? tl("Invoice not found.")}</Alert>;
  return <>
    <PageHeader title="New debit note / purchase return"
      subtitle={<>{rich(tl("Against {invoice} (bill {bill})", { bill: inv.supplierInvoiceNumber }), { invoice: <Link href={`${c.path}/supplier-invoices/${inv.id}`}>{inv.number}</Link> })} · {inv.supplierName} · {date(inv.invoiceDate)}{" "}{tl("· outstanding {amount}", { amount: money(inv.outstanding) })}</>} />
    {inv.status !== "Posted" ? <Alert kind="warning">{tl("Debit notes can only be raised against posted invoices.")}</Alert>
      : <SupplierDebitNoteForm invoice={inv} onSaved={(id) => router.replace(`${c.path}/supplier-debit-notes/${id}`)} />}
  </>;
}

export default function NewSupplierDebitNote() { return <Suspense fallback={<Loading />}><NewNote /></Suspense>; }
