"use client";
import { useRouter } from "next/navigation";
import { useCompany } from "@/lib/company";
import { PageHeader } from "@/components/ui";
import { PurchaseContractForm } from "@/components/PurchaseContractForm";

export default function NewPurchaseContract() {
  const c = useCompany();
  const router = useRouter();
  return <>
    <PageHeader title="New purchase contract" subtitle="Agree quantities and rates with a supplier for a period." />
    <PurchaseContractForm onSaved={(p) => router.replace(`${c.path}/purchase-contracts/${p.id}`)} />
  </>;
}
