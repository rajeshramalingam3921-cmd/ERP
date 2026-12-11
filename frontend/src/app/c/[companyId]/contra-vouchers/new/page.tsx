"use client";
import { useRouter } from "next/navigation";
import { useCompany } from "@/lib/company";
import { PageHeader } from "@/components/ui";
import { ContraVoucherForm } from "@/components/AccountingDocForms";

export default function NewContraVoucher() {
  const c = useCompany();
  const router = useRouter();
  return <>
    <PageHeader title="New contra voucher" subtitle="Move money between cash and bank ledgers." />
    <ContraVoucherForm onSaved={(id) => router.replace(`${c.path}/contra-vouchers/${id}`)} />
  </>;
}
