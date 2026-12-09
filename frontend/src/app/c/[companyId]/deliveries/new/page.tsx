"use client";
import { useRouter, useSearchParams } from "next/navigation";
import { Suspense, useState } from "react";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { useApi } from "@/lib/hooks";
import type { Customer, Paged, SalesOrder } from "@/lib/types";
import { Alert, Field, Loading, PageHeader } from "@/components/ui";
import { DeliveryForm } from "@/components/DeliveryForm";

function NewDelivery() {
  const c = useCompany();
  const router = useRouter();
  const [orderId, setOrderId] = useState(useSearchParams().get("order") ?? "");
  const { data: orders } = useApi<Paged<SalesOrder>>(`${c.base}/sales-orders${qs({ status: "Approved", pageSize: 200 })}`);
  const { data: order, error, loading } = useApi<SalesOrder>(orderId ? `${c.base}/sales-orders/${orderId}` : null);
  const { data: customer } = useApi<Customer>(order && c.has("customers.view") ? `${c.base}/customers/${order.customerId}` : null);
  const pending = (orders?.items ?? []).filter((o) => !o.fullyDelivered);
  return <>
    <PageHeader title="New delivery challan" subtitle="Dispatch goods against an approved sales order. Partial deliveries are allowed." />
    <div className="filters">
      <Field label="Sales order">
        <select aria-label="Sales order" value={orderId} onChange={(e) => setOrderId(e.target.value)}>
          <option value="">Select an approved order…</option>
          {pending.map((o) => <option key={o.id} value={o.id}>{o.number} · {o.customerName}</option>)}
          {order && !pending.some((o) => o.id === order.id) && <option value={order.id}>{order.number} · {order.customerName}</option>}
        </select>
      </Field>
    </div>
    <Alert>{error}</Alert>
    {orderId && loading ? <Loading /> : order && (order.status !== "Approved"
      ? <Alert kind="warning">Order {order.number} is {order.status}; only approved orders can be delivered.</Alert>
      : <DeliveryForm key={order.id} order={order} shippingDefault={customer ? customer.shippingAddress ?? customer.billingAddress : null}
          onSaved={(id) => router.replace(`${c.path}/deliveries/${id}`)} />)}
  </>;
}

export default function NewDeliveryPage() { return <Suspense fallback={<Loading />}><NewDelivery /></Suspense>; }
