"use client";
import Link from "@/components/Link";
import { useRouter, useSearchParams } from "next/navigation";
import { Suspense } from "react";
import { useCompany } from "@/lib/company";
import { useApi } from "@/lib/hooks";
import type { Requisition } from "@/lib/types";
import { Alert, Empty, Loading, PageHeader } from "@/components/ui";
import { SupplierQuotationForm } from "@/components/AccountingDocForms";
import { useT } from "@/lib/i18n";

function NewQuotation() {
  const tl = useT();
  const c = useCompany();
  const router = useRouter();
  const requisitionId = useSearchParams().get("requisition");
  const { data: req, error, loading } = useApi<Requisition>(requisitionId ? `${c.base}/purchase-requisitions/${requisitionId}` : null);
  if (!requisitionId) return <><PageHeader title="Record supplier quotation" />
    <Empty title="Open an approved requisition and choose “Supplier quotations”."><Link href={`${c.path}/purchase-requisitions`}>{tl("Requisitions")}</Link></Empty></>;
  if (loading) return <Loading />;
  if (error || !req) return <Alert>{error ?? tl("Requisition not found.")}</Alert>;
  return <>
    <PageHeader title="Record supplier quotation" subtitle={<>{tl("For requisition")}{" "}<Link href={`${c.path}/purchase-requisitions/${req.id}`}>{req.number}</Link></>} />
    {req.status !== "Approved" ? <Alert kind="warning">{tl("Quotations are recorded against approved requisitions.")}</Alert>
      : <SupplierQuotationForm requisition={req} onSaved={() => router.replace(`${c.path}/supplier-quotations/compare/${req.id}`)} />}
  </>;
}

export default function NewSupplierQuotation() { return <Suspense fallback={<Loading />}><NewQuotation /></Suspense>; }
