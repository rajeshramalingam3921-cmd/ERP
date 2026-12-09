"use client";
import { useRouter, useSearchParams } from "next/navigation";
import { Suspense } from "react";
import { useCompany } from "@/lib/company";
import { Loading, PageHeader } from "@/components/ui";
import { SalesInvoiceForm } from "@/components/SalesInvoiceForm";

function NewInvoice() {
  const c = useCompany();
  const router = useRouter();
  const sp = useSearchParams();
  const initial = { customerId: sp.get("customer") ?? undefined, orderId: sp.get("order") ?? undefined, deliveryId: sp.get("delivery") ?? undefined };
  return <>
    <PageHeader title="New sales invoice" subtitle="Bill delivered goods, undelivered order quantity or other charges. Partial invoicing is allowed." />
    <SalesInvoiceForm initial={initial} onSaved={(id) => router.replace(`${c.path}/sales-invoices/${id}`)} />
  </>;
}

export default function NewSalesInvoice() { return <Suspense fallback={<Loading />}><NewInvoice /></Suspense>; }
