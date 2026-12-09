"use client";
import { useRouter, useSearchParams } from "next/navigation";
import { Suspense } from "react";
import { useCompany } from "@/lib/company";
import { useApi } from "@/lib/hooks";
import type { Requisition } from "@/lib/types";
import { Alert, Loading, PageHeader } from "@/components/ui";
import { PurchaseOrderForm } from "@/components/PurchaseOrderForm";

function NewPo() {
  const c = useCompany();
  const router = useRouter();
  const reqId = useSearchParams().get("requisition");
  const { data: req, error, loading } = useApi<Requisition>(reqId ? `${c.base}/purchase-requisitions/${reqId}` : null);
  if (reqId && loading) return <Loading />;
  return <>
    <PageHeader title="New purchase order" subtitle={req ? `Converting requisition ${req.number}` : "Order goods or services from a supplier."} />
    <Alert>{error}</Alert>
    <PurchaseOrderForm requisition={req ?? undefined} onSaved={(p) => router.replace(`${c.path}/purchase-orders/${p.id}`)} />
  </>;
}

export default function NewPurchaseOrder() { return <Suspense fallback={<Loading />}><NewPo /></Suspense>; }
