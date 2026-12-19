"use client";
import { useRouter, useSearchParams } from "next/navigation";
import { Suspense } from "react";
import { useCompany } from "@/lib/company";
import { PageHeader } from "@/components/ui";
import { StockAdjustmentForm } from "@/components/StockAdjustmentForm";

function NewStockAdjustmentForm() {
  const c = useCompany();
  const router = useRouter();
  const workOrderId = useSearchParams().get("workOrder") ?? undefined;
  return <StockAdjustmentForm workOrderId={workOrderId} onSaved={(a) => router.replace(`${c.path}/stock-adjustments/${a.id}`)} />;
}

export default function NewStockAdjustment() {
  return <>
    <PageHeader title="New stock adjustment" subtitle="Saved as a draft; submit it to post (or to send for approval)." />
    <Suspense><NewStockAdjustmentForm /></Suspense>
  </>;
}
