"use client";
import { useRouter, useSearchParams } from "next/navigation";
import { Suspense } from "react";
import { useCompany } from "@/lib/company";
import { useApi } from "@/lib/hooks";
import type { Requisition } from "@/lib/types";
import type { PurchaseContract } from "@/lib/enterpriseP3Types";
import { Alert, Loading, PageHeader } from "@/components/ui";
import { PurchaseOrderForm } from "@/components/PurchaseOrderForm";

function NewPo() {
  const c = useCompany();
  const router = useRouter();
  const params = useSearchParams();
  const reqId = params.get("requisition");
  const contractId = reqId ? null : params.get("contract");
  const { data: req, error, loading } = useApi<Requisition>(reqId ? `${c.base}/purchase-requisitions/${reqId}` : null);
  const { data: contract, error: cErr, loading: cLoading } = useApi<PurchaseContract>(contractId ? `${c.base}/purchase-contracts/${contractId}` : null);
  if ((reqId && loading) || (contractId && cLoading)) return <Loading />;
  const subtitle = req ? `Converting requisition ${req.number}` : contract ? `Releasing against contract ${contract.number} — rates, units and GST are fixed by the contract.` : "Order goods or services from a supplier.";
  return <>
    <PageHeader title="New purchase order" subtitle={subtitle} />
    <Alert>{error ?? cErr}</Alert>
    {contract && contract.status !== "Active" ? <Alert>This contract is not active, so no purchase order can be released against it.</Alert>
      : <PurchaseOrderForm requisition={req ?? undefined} contract={contract ?? undefined} onSaved={(p) => router.replace(`${c.path}/purchase-orders/${p.id}`)} />}
  </>;
}

export default function NewPurchaseOrder() { return <Suspense fallback={<Loading />}><NewPo /></Suspense>; }
