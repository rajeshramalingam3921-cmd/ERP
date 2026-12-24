"use client";
import Link from "@/components/Link";
import { useRouter } from "next/navigation";
import { useState } from "react";
import { api, qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money, parseDecimal, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { Customer, Item, Paged } from "@/lib/types";
import { addDays, CONTRACT_KIND, CONTRACT_STATE, type ServiceContract, type ServiceContractKind } from "@/lib/enterpriseP5Types";
import { Alert, Badge, Button, Empty, Field, Loading, Modal, PageHeader } from "@/components/ui";
import { BranchSelect, defaultBranchId } from "@/components/purchasing";
import { useT } from "@/lib/i18n";

type Form = { branchId: string; customerId: string; kind: ServiceContractKind; start: string; end: string; value: string; visits: string; response: string; notes: string;
  items: { itemId: string; serial: string }[] };

export default function ServiceContractsPage() {
  const tl = useT();
  const c = useCompany();
  const router = useRouter();
  const [view, setView] = useState<"all" | "expiring">("all");
  const { data, error, loading } = useApi<ServiceContract[]>(`${c.base}/service-contracts${qs({ expiringBy: view === "expiring" ? addDays(todayIso(), 60) : undefined })}`);
  const [form, setForm] = useState<Form | null>(null);
  const customers = useApi<Paged<Customer>>(form ? `${c.base}/customers?pageSize=200` : null);
  const items = useApi<Paged<Item>>(form ? `${c.base}/items?pageSize=200` : null);
  const act = useAction();
  const set = (p: Partial<Form>) => form && setForm({ ...form, ...p });
  const create = () => act.run(async () => {
    if (!form) return;
    const value = parseDecimal(form.value || "0", 2);
    if (value === null || value < 0) { act.setError(tl("Contract value is an amount with at most 2 decimals.")); return; }
    const sc = await api<ServiceContract>(`${c.base}/service-contracts`, { method: "POST", body: {
      branchId: form.branchId, customerId: form.customerId, kind: form.kind, startDate: form.start, endDate: form.end, contractValue: value,
      visitsIncluded: form.visits.trim() ? Number(form.visits) : null, responseHours: form.response.trim() ? Number(form.response) : null, notes: form.notes || null,
      items: form.items.filter((i) => i.itemId).map((i) => ({ itemId: i.itemId, serialNumber: i.serial || null })) } });
    setForm(null);
    router.push(`${c.path}/service-contracts/${sc.id}`);
  }, tl("Contract drafted. Someone with sales approval activates it."));
  return (
    <>
      <PageHeader title="Service contracts" subtitle="Warranties and AMCs: period, visits included and the equipment covered. Bill the contract value with a sales invoice."
        actions={c.has("sales.create") && <Button variant="primary" onClick={() => {
          const t = todayIso();
          setForm({ branchId: defaultBranchId(c.branches), customerId: "", kind: "Amc", start: t, end: addDays(addDays(t, 365), -1), value: "0", visits: "4", response: "24", notes: "", items: [] });
        }}>{tl("New contract")}</Button>} />
      <Alert>{error ?? (form ? null : act.error)}</Alert>
      <div className="row gap-sm" role="tablist">
        <Button variant={view === "all" ? "primary" : "ghost"} onClick={() => setView("all")}>{tl("All")}</Button>
        <Button variant={view === "expiring" ? "primary" : "ghost"} onClick={() => setView("expiring")}>{tl("Expiring in 60 days")}</Button>
      </div>
      <div className="card">
        {loading && !data ? <Loading /> : !data?.length ? <Empty title={view === "expiring" ? tl("No active contract expires in the next 60 days.") : tl("No service contracts yet.")} /> :
          <div className="table-wrap"><table>
            <thead><tr><th>{tl("Number")}</th><th>{tl("Customer")}</th><th>{tl("Kind")}</th><th>{tl("Period")}</th><th className="num">{tl("Value")}</th><th className="num">{tl("Visits used")}</th><th>{tl("Status")}</th></tr></thead>
            <tbody>{data.map((x) => (
              <tr key={x.id}><td className="mono"><Link href={`${c.path}/service-contracts/${x.id}`}>{x.number}</Link></td><td>{x.customerName}</td><td>{tl(CONTRACT_KIND[x.kind])}</td>
                <td>{date(x.startDate)} – {date(x.endDate)}</td><td className="num">{money(x.contractValue)}</td>
                <td className="num">{x.visitsUsed}{x.visitsIncluded !== null && ` / ${x.visitsIncluded}`}</td>
                <td><Badge tone={CONTRACT_STATE[x.state]}>{x.state}</Badge>{x.state === "Expiring" && <span className="small muted">{" "}{tl("{daysToExpiry} days", { daysToExpiry: x.daysToExpiry })}</span>}</td></tr>
            ))}</tbody>
          </table></div>}
      </div>
      <Modal size="lg" title="New service contract" open={form !== null} onClose={() => setForm(null)}
        footer={<><Button onClick={() => setForm(null)}>{tl("Back")}</Button><Button variant="primary" busy={act.busy} onClick={() => void create()}>{tl("Save draft")}</Button></>}>
        {form && <div className="stack"><Alert>{act.error}</Alert>
          <div className="form-grid">
            <BranchSelect value={form.branchId} onChange={(branchId) => set({ branchId })} />
            <Field label="Customer" required><select aria-label={tl("Customer")} value={form.customerId} onChange={(e) => set({ customerId: e.target.value })}>
              <option value="">{tl("Select…")}</option>{(customers.data?.items ?? []).map((x) => <option key={x.id} value={x.id}>{x.code} · {x.name}</option>)}</select></Field>
            <Field label="Kind"><select aria-label={tl("Kind")} value={form.kind} onChange={(e) => set({ kind: e.target.value as ServiceContractKind })}>
              {(Object.keys(CONTRACT_KIND) as ServiceContractKind[]).map((k) => <option key={k} value={k}>{tl(CONTRACT_KIND[k])}</option>)}</select></Field>
            <Field label="Starts"><input type="date" value={form.start} onChange={(e) => set({ start: e.target.value })} /></Field>
            <Field label="Ends"><input type="date" value={form.end} onChange={(e) => set({ end: e.target.value })} /></Field>
            <Field label="Contract value"><input inputMode="decimal" value={form.value} onChange={(e) => set({ value: e.target.value })} /></Field>
            <Field label="Visits included" hint="Blank for unlimited"><input inputMode="numeric" value={form.visits} onChange={(e) => set({ visits: e.target.value })} /></Field>
            <Field label="Response time (hours)"><input inputMode="numeric" value={form.response} onChange={(e) => set({ response: e.target.value })} /></Field>
          </div>
          <Field label="Notes"><input value={form.notes} maxLength={1000} onChange={(e) => set({ notes: e.target.value })} /></Field>
          <div className="row"><h3>{tl("Equipment covered")}</h3><div className="spacer" />
            <Button onClick={() => set({ items: [...form.items, { itemId: "", serial: "" }] })}>{tl("+ Add item")}</Button></div>
          {!form.items.length && <p className="muted small">{tl("No lines: the contract covers all of the customer's equipment.")}</p>}
          {form.items.map((l, i) => (
            <div className="row gap-sm" key={i}>
              <select aria-label={tl("Covered item {n}", { n: i + 1 })} value={l.itemId} onChange={(e) => set({ items: form.items.map((x, j) => j === i ? { ...x, itemId: e.target.value } : x) })}>
                <option value="">{tl("Select item…")}</option>{(items.data?.items ?? []).map((x) => <option key={x.id} value={x.id}>{x.code} · {x.name}</option>)}</select>
              <input aria-label={tl("Serial {n}", { n: i + 1 })} placeholder={tl("Serial (blank = all units)")} value={l.serial} maxLength={100}
                onChange={(e) => set({ items: form.items.map((x, j) => j === i ? { ...x, serial: e.target.value } : x) })} />
              <Button variant="ghost" onClick={() => set({ items: form.items.filter((_, j) => j !== i) })}>{tl("Remove")}</Button>
            </div>))}
        </div>}
      </Modal>
    </>
  );
}
