"use client";
import { useRouter, useSearchParams } from "next/navigation";
import { Suspense } from "react";
import { useCompany } from "@/lib/company";
import { useApi } from "@/lib/hooks";
import type { Quotation } from "@/lib/types";
import { Alert, Loading, PageHeader } from "@/components/ui";
import { SalesDocForm } from "@/components/SalesDocForm";

function NewOrder() {
  const c = useCompany();
  const router = useRouter();
  const qid = useSearchParams().get("quotation");
  const { data: q, error, loading } = useApi<Quotation>(qid ? `${c.base}/quotations/${qid}` : null);
  if (qid && loading) return <Loading />;
  return <>
    <PageHeader title="New sales order" subtitle={q ? `Converting quotation ${q.number}` : "Record a confirmed customer order."} />
    <Alert>{error}</Alert>
    <SalesDocForm kind="order" quotation={q ?? undefined} onSaved={(id) => router.replace(`${c.path}/sales-orders/${id}`)} />
  </>;
}

export default function NewSalesOrder() { return <Suspense fallback={<Loading />}><NewOrder /></Suspense>; }
