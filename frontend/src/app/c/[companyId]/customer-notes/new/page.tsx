"use client";
import Link from "@/components/Link";
import { useRouter, useSearchParams } from "next/navigation";
import { Suspense } from "react";
import { useCompany } from "@/lib/company";
import { date, money } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { SalesInvoice } from "@/lib/types";
import { Alert, Empty, Loading, PageHeader } from "@/components/ui";
import { CustomerNoteForm } from "@/components/CustomerNoteForm";
import { rich, useT } from "@/lib/i18n";

function NewNote() {
  const tl = useT();
  const c = useCompany();
  const router = useRouter();
  const invoiceId = useSearchParams().get("invoice");
  const { data: inv, error, loading } = useApi<SalesInvoice>(invoiceId ? `${c.base}/sales-invoices/${invoiceId}` : null);
  if (!invoiceId) return <><PageHeader title="New credit / debit note" />
    <Empty title="Open a posted sales invoice and choose “Credit / debit note”."><Link href={`${c.path}/sales-invoices?status=Posted`}>{tl("Posted invoices")}</Link></Empty></>;
  if (loading) return <Loading />;
  if (error || !inv) return <Alert>{error ?? tl("Invoice not found.")}</Alert>;
  return <>
    <PageHeader title="New credit / debit note"
      subtitle={<>{rich(tl("Against invoice {number}"), { number: <Link href={`${c.path}/sales-invoices/${inv.id}`}>{inv.number}</Link> })} · {inv.customerName} · {date(inv.invoiceDate)}{" "}{tl("· outstanding {amount}", { amount: money(inv.outstanding) })}</>} />
    {inv.status !== "Posted" ? <Alert kind="warning">{tl("Notes can only be raised against posted invoices.")}</Alert>
      : <CustomerNoteForm invoice={inv} onSaved={(id) => router.replace(`${c.path}/customer-notes/${id}`)} />}
  </>;
}

export default function NewCustomerNote() { return <Suspense fallback={<Loading />}><NewNote /></Suspense>; }
