"use client";
import { useRouter } from "next/navigation";
import { useCompany } from "@/lib/company";
import { PageHeader } from "@/components/ui";
import { RequisitionForm } from "@/components/RequisitionForm";

export default function NewRequisition() {
  const c = useCompany();
  const router = useRouter();
  return <>
    <PageHeader title="New purchase requisition" subtitle="Request goods or services; an approved requisition can be converted into a purchase order." />
    <RequisitionForm onSaved={(r) => router.replace(`${c.path}/purchase-requisitions/${r.id}`)} />
  </>;
}
