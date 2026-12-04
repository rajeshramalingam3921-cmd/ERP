"use client";
import { useRouter } from "next/navigation";
import { useCompany } from "@/lib/company";
import { PageHeader } from "@/components/ui";
import { StockTransferForm } from "@/components/StockTransferForm";

export default function NewStockTransfer() {
  const c = useCompany();
  const router = useRouter();
  return <>
    <PageHeader title="New stock transfer" subtitle="Saved as a draft; post it to move the stock." />
    <StockTransferForm onSaved={(t) => router.replace(`${c.path}/stock-transfers/${t.id}`)} />
  </>;
}
