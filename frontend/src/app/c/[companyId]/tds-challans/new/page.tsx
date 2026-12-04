"use client";
import { useRouter } from "next/navigation";
import { useCompany } from "@/lib/company";
import { PageHeader } from "@/components/ui";
import { TdsChallanForm } from "@/components/TdsChallanForm";

export default function NewTdsChallan() {
  const c = useCompany();
  const router = useRouter();
  return (
    <>
      <PageHeader title="Record TDS challan" subtitle="Enter the deposit as shown on the bank's challan receipt." />
      <TdsChallanForm onSaved={(id) => router.replace(`${c.path}/tds-challans/${id}`)} />
    </>
  );
}
