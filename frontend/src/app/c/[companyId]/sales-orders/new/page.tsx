"use client";
import { useRouter, useSearchParams } from "next/navigation";
import { Suspense } from "react";
import { useCompany } from "@/lib/company";
import { useApi } from "@/lib/hooks";
import type { Quotation } from "@/lib/types";
import type { SalesContract } from "@/lib/enterpriseP3Types";
import { Alert, Loading, PageHeader } from "@/components/ui";
import { SalesDocForm } from "@/components/SalesDocForm";
import { useT } from "@/lib/i18n";

function NewOrder() {
  const tl = useT();
  const c = useCompany();
  const router = useRouter();
  const params = useSearchParams();
  const qid = params.get("quotation");
  const cid = qid ? null : params.get("contract");
  const { data: q, error, loading } = useApi<Quotation>(qid ? `${c.base}/quotations/${qid}` : null);
  const { data: sc, error: cErr, loading: cLoading } = useApi<SalesContract>(cid ? `${c.base}/sales-contracts/${cid}` : null);
  if ((qid && loading) || (cid && cLoading)) return <Loading />;
  const subtitle = q ? tl("Converting quotation {number}", { number: q.number }) : sc ? tl("Releasing against contract {number} — price, discount and GST are fixed by the contract.", { number: sc.number }) : tl("Record a confirmed customer order.");
  return <>
    <PageHeader title="New sales order" subtitle={subtitle} />
    <Alert>{error ?? cErr}</Alert>
    {sc && sc.status !== "Active" ? <Alert>{tl("This contract is not active, so no order can be released against it.")}</Alert>
      : <SalesDocForm kind="order" quotation={q ?? undefined} contract={sc ?? undefined} onSaved={(id) => router.replace(`${c.path}/sales-orders/${id}`)} />}
  </>;
}

export default function NewSalesOrder() { return <Suspense fallback={<Loading />}><NewOrder /></Suspense>; }
