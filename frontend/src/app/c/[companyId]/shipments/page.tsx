"use client";
import Link from "@/components/Link";
import { useRouter } from "next/navigation";
import { useState } from "react";
import { api, newIdempotencyKey, qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money, parseDecimal, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { Paged } from "@/lib/types";
import { SHIPMENT_STATUS, type Carrier, type OpenDelivery, type Shipment, type ShipmentStatus } from "@/lib/enterpriseP5Types";
import { Alert, Badge, Button, Empty, Field, Loading, Modal, PageHeader, Pagination } from "@/components/ui";
import { BranchSelect, defaultBranchId } from "@/components/purchasing";
import { addDays } from "@/lib/enterpriseP5Types";
import { useT, rich } from "@/lib/i18n";

type Form = { key: string; branchId: string; carrierId: string; planned: string; expected: string; vehicle: string; driver: string; phone: string; lr: string;
  freight: string; terms: "Paid" | "ToPay"; notes: string; deliveryIds: string[] };

export default function ShipmentsPage() {
  const tl = useT();
  const c = useCompany();
  const router = useRouter();
  const [status, setStatus] = useState<ShipmentStatus | "">("");
  const [page, setPage] = useState(1);
  const { data, error, loading } = useApi<Paged<Shipment>>(`${c.base}/transport/shipments${qs({ status: status || undefined, page })}`);
  const carriers = useApi<Carrier[]>(`${c.base}/transport/carriers`);
  const [form, setForm] = useState<Form | null>(null);
  const open = useApi<OpenDelivery[]>(form ? `${c.base}/transport/open-deliveries${qs({ branchId: form.branchId })}` : null);
  const act = useAction();
  const can = c.has("sales.deliver");
  const active = (carriers.data ?? []).filter((x) => x.isActive);
  const set = (p: Partial<Form>) => form && setForm({ ...form, ...p });
  const create = () => act.run(async () => {
    if (!form) return;
    const freight = parseDecimal(form.freight || "0", 2);
    if (freight === null || freight < 0) { act.setError(tl("Freight is an amount with at most 2 decimals.")); return; }
    const s = await api<Shipment>(`${c.base}/transport/shipments`, { method: "POST", headers: { "Idempotency-Key": form.key }, body: {
      branchId: form.branchId, carrierId: form.carrierId, plannedDate: form.planned, expectedDeliveryDate: form.expected, vehicleNumber: form.vehicle || null,
      driverName: form.driver || null, driverPhone: form.phone || null, lrNumber: form.lr || null, freightAmount: freight, freightTerms: form.terms,
      notes: form.notes || null, deliveryIds: form.deliveryIds } });
    setForm(null);
    router.push(`${c.path}/shipments/${s.id}`);
  }, tl("Shipment planned."));
  return (
    <>
      <PageHeader title="Shipments" subtitle="Transport orders that carry dispatched deliveries to the customer, with proof of delivery."
        actions={can && <Button variant="primary" disabled={!active.length} onClick={() => {
          const t = todayIso();
          setForm({ key: newIdempotencyKey(), branchId: defaultBranchId(c.branches), carrierId: active[0]?.id ?? "", planned: t, expected: addDays(t, 2), vehicle: "", driver: "",
            phone: "", lr: "", freight: "0", terms: "Paid", notes: "", deliveryIds: [] });
        }}>{tl("Plan shipment")}</Button>} />
      {can && carriers.data && !active.length && <Alert kind="info">{rich(tl("Add a carrier first, under {link}."), { link: <Link href={`${c.path}/carriers`}>{tl("Carriers")}</Link> })}</Alert>}
      <Alert>{error ?? (form ? null : act.error)}</Alert>
      <div className="row gap-sm">
        <Field label="Status"><select value={status} onChange={(e) => { setStatus(e.target.value as ShipmentStatus | ""); setPage(1); }}>
          <option value="">{tl("All")}</option>{(Object.keys(SHIPMENT_STATUS) as ShipmentStatus[]).map((s) => <option key={s} value={s}>{tl(SHIPMENT_STATUS[s].label)}</option>)}</select></Field>
      </div>
      <div className="card">
        {loading && !data ? <Loading /> : !data?.items.length ? <Empty title="No shipments yet." /> : <>
          <div className="table-wrap"><table>
            <thead><tr><th>{tl("Number")}</th><th>{tl("Carrier")}</th><th>{tl("Vehicle / LR")}</th><th>{tl("Planned")}</th><th>{tl("Expected")}</th><th className="num">{tl("Deliveries")}</th><th className="num">{tl("Freight")}</th><th>{tl("Status")}</th></tr></thead>
            <tbody>{data.items.map((s) => (
              <tr key={s.id}><td className="mono"><Link href={`${c.path}/shipments/${s.id}`}>{s.number}</Link></td><td>{s.carrierName}</td>
                <td className="mono">{[s.vehicleNumber, s.lrNumber].filter(Boolean).join(" · ")}</td><td>{date(s.plannedDate)}</td>
                <td>{date(s.expectedDeliveryDate)}{s.late && <> <Badge tone="warn">{tl("Late")}</Badge></>}</td><td className="num">{s.deliveries.length}</td>
                <td className="num">{money(s.freightAmount)}</td><td><Badge tone={SHIPMENT_STATUS[s.status].tone}>{SHIPMENT_STATUS[s.status].label}</Badge></td></tr>
            ))}</tbody>
          </table></div>
          <Pagination page={data.page} pageSize={data.pageSize} total={data.total} onPage={setPage} /></>}
      </div>
      <Modal size="lg" title="Plan shipment" open={form !== null} onClose={() => setForm(null)}
        footer={<><Button onClick={() => setForm(null)}>{tl("Back")}</Button><Button variant="primary" busy={act.busy} onClick={() => void create()}>{tl("Save shipment")}</Button></>}>
        {form && <div className="stack"><Alert>{act.error}</Alert>
          <div className="form-grid">
            <BranchSelect value={form.branchId} onChange={(branchId) => set({ branchId, deliveryIds: [] })} />
            <Field label="Carrier" required><select aria-label={tl("Carrier")} value={form.carrierId} onChange={(e) => set({ carrierId: e.target.value })}>
              {active.map((x) => <option key={x.id} value={x.id}>{x.code} · {x.name}</option>)}</select></Field>
            <Field label="Planned dispatch"><input type="date" value={form.planned} onChange={(e) => set({ planned: e.target.value })} /></Field>
            <Field label="Expected delivery"><input type="date" value={form.expected} onChange={(e) => set({ expected: e.target.value })} /></Field>
            <Field label="Vehicle number"><input value={form.vehicle} maxLength={20} onChange={(e) => set({ vehicle: e.target.value })} /></Field>
            <Field label="LR / docket number"><input value={form.lr} maxLength={50} onChange={(e) => set({ lr: e.target.value })} /></Field>
            <Field label="Driver"><input value={form.driver} maxLength={100} onChange={(e) => set({ driver: e.target.value })} /></Field>
            <Field label="Driver phone"><input value={form.phone} maxLength={30} onChange={(e) => set({ phone: e.target.value })} /></Field>
            <Field label="Freight" hint="For planning and carrier comparison; book the transporter's bill in purchasing"><input inputMode="decimal" value={form.freight} onChange={(e) => set({ freight: e.target.value })} /></Field>
            <Field label="Freight terms"><select aria-label={tl("Freight terms")} value={form.terms} onChange={(e) => set({ terms: e.target.value as Form["terms"] })}>
              <option value="Paid">{tl("Paid by us")}</option><option value="ToPay">{tl("To pay (customer)")}</option></select></Field>
          </div>
          <h3>{tl("Dispatched deliveries waiting for transport")}</h3>
          {open.loading && !open.data ? <Loading /> : !open.data?.length ? <p className="muted">{tl("No dispatched deliveries are waiting at this branch.")}</p> :
            <div className="table-wrap"><table><thead><tr><th /><th>{tl("Delivery")}</th><th>{tl("Date")}</th><th>{tl("Customer")}</th><th>{tl("Ship to")}</th></tr></thead>
              <tbody>{open.data.map((d) => (
                <tr key={d.id}><td><input type="checkbox" aria-label={tl("Ship {number}", { number: d.number })} checked={form.deliveryIds.includes(d.id)}
                  onChange={(e) => set({ deliveryIds: e.target.checked ? [...form.deliveryIds, d.id] : form.deliveryIds.filter((x) => x !== d.id) })} /></td>
                  <td className="mono">{d.number}</td><td>{date(d.deliveryDate)}</td><td>{d.customerName}</td><td className="small">{d.shippingAddress ?? ""}</td></tr>
              ))}</tbody></table></div>}
        </div>}
      </Modal>
    </>
  );
}
