"use client";
import { useRouter } from "next/navigation";
import { useCompany } from "@/lib/company";
import { PageHeader } from "@/components/ui";
import { LandedCostForm } from "@/components/LandedCostForm";

export default function NewLandedCost() {
  const c = useCompany();
  const router = useRouter();
  return <>
    <PageHeader title="New landed cost voucher" subtitle="Saved as a draft with a preview of the apportionment; an approver posts it." />
    <LandedCostForm onSaved={(v) => router.replace(`${c.path}/landed-costs/${v.id}`)} />
  </>;
}
