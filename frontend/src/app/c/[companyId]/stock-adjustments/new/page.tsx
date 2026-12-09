"use client";
import { useRouter } from "next/navigation";
import { useCompany } from "@/lib/company";
import { PageHeader } from "@/components/ui";
import { StockAdjustmentForm } from "@/components/StockAdjustmentForm";

export default function NewStockAdjustment() {
  const c = useCompany();
  const router = useRouter();
  return <>
    <PageHeader title="New stock adjustment" subtitle="Saved as a draft; submit it to post (or to send for approval)." />
    <StockAdjustmentForm onSaved={(a) => router.replace(`${c.path}/stock-adjustments/${a.id}`)} />
  </>;
}
