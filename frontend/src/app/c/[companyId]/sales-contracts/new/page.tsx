"use client";
import { useRouter } from "next/navigation";
import { useCompany } from "@/lib/company";
import { PageHeader } from "@/components/ui";
import { SalesDocForm } from "@/components/SalesDocForm";

export default function NewSalesContract() {
  const c = useCompany();
  const router = useRouter();
  return <>
    <PageHeader title="New sales contract" subtitle="Agree quantities and prices with a customer for a period." />
    <SalesDocForm kind="contract" onSaved={(id) => router.replace(`${c.path}/sales-contracts/${id}`)} />
  </>;
}
