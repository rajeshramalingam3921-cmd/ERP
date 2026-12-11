"use client";
import { useRouter, useSearchParams } from "next/navigation";
import { Suspense, useState } from "react";
import { useCompany } from "@/lib/company";
import { Loading, PageHeader } from "@/components/ui";
import { CustomerSelect, useCustomers } from "@/components/sales";
import { CustomerRefundForm } from "@/components/AccountingDocForms";

function NewRefund() {
  const c = useCompany();
  const router = useRouter();
  const { customers } = useCustomers();
  const [customerId, setCustomerId] = useState(useSearchParams().get("customer") ?? "");
  return <>
    <PageHeader title="New customer refund" subtitle="Pay back an unapplied receipt or credit-note balance." />
    <div className="card"><div className="card-body"><div className="form-grid"><CustomerSelect value={customerId} onChange={setCustomerId} customers={customers} /></div></div></div>
    {customerId && <CustomerRefundForm key={customerId} customerId={customerId} onSaved={(id) => router.replace(`${c.path}/customer-refunds/${id}`)} />}
  </>;
}

export default function NewCustomerRefund() { return <Suspense fallback={<Loading />}><NewRefund /></Suspense>; }
