"use client";
import { useRouter } from "next/navigation";
import { useCompany } from "@/lib/company";
import { PageHeader } from "@/components/ui";
import { SalesDocForm } from "@/components/SalesDocForm";

export default function NewQuotation() {
  const c = useCompany();
  const router = useRouter();
  return <>
    <PageHeader title="New quotation" subtitle="Offer prices, discounts and GST to a customer." />
    <SalesDocForm kind="quotation" onSaved={(id) => router.replace(`${c.path}/quotations/${id}`)} />
  </>;
}
