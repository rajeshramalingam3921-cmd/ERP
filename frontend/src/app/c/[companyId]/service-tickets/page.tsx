"use client";
import { useState } from "react";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, todayIso, words } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { qs } from "@/lib/api";
import { CONTRACT_KIND, type ServiceContract } from "@/lib/enterpriseP5Types";
import type { Customer, Item, Paged } from "@/lib/types";
import type { ServiceTicket, TicketPriority, TicketStatus } from "@/lib/phase11Types";
import { Alert, Badge, Button, Field, Loading, Modal, PageHeader } from "@/components/ui";
import { useT } from "@/lib/i18n";

export default function ServiceTicketsPage() {
  const tl = useT();
  const c = useCompany();
  const [statusFilter, setStatusFilter] = useState("");
  const { data: tickets, loading, error, reload } = useApi<ServiceTicket[]>(`${c.base}/crm/tickets${statusFilter ? `?status=${statusFilter}` : ""}`);
  const { data: custPage } = useApi<Paged<Customer>>(`${c.base}/customers?pageSize=200`);
  const { data: itemPage } = useApi<Paged<Item>>(`${c.base}/items?pageSize=200`);
  const customers = custPage?.items ?? [];
  const items = itemPage?.items ?? [];
  const act = useAction();

  const [editing, setEditing] = useState<ServiceTicket | "new" | null>(null);
  const [customerId, setCustomerId] = useState("");
  const [itemId, setItemId] = useState("");
  const [serialNumber, setSerialNumber] = useState("");
  const [contractRef, setContractRef] = useState("");
  const [contractId, setContractId] = useState("");
  const [subject, setSubject] = useState("");
  const [description, setDescription] = useState("");
  const [priority, setPriority] = useState<TicketPriority>("Medium");
  const [status, setStatus] = useState<TicketStatus>("Open");
  const [openedOn, setOpenedOn] = useState(todayIso);
  const [dueOn, setDueOn] = useState("");
  const [resolutionNotes, setResolutionNotes] = useState("");
  // Active warranties and AMCs that cover this customer, item and serial on the opening date.
  const coverage = useApi<ServiceContract[]>(editing && customerId && c.has("sales.view")
    ? `${c.base}/service-contracts/coverage${qs({ customerId, itemId: itemId || undefined, serial: serialNumber || undefined, on: openedOn })}` : null);
  const covering = coverage.data ?? [];

  const openNew = () => {
    setEditing("new"); setCustomerId(customers[0]?.id ?? ""); setItemId(""); setSerialNumber(""); setContractRef(""); setContractId("");
    setSubject(""); setDescription(""); setPriority("Medium"); setStatus("Open"); setOpenedOn(todayIso()); setDueOn(""); setResolutionNotes("");
  };
  const openEdit = (t: ServiceTicket) => {
    setEditing(t); setCustomerId(t.customerId); setItemId(t.itemId ?? ""); setSerialNumber(t.serialNumber ?? "");
    setContractRef(t.contractRef ?? ""); setContractId(t.serviceContractId ?? ""); setSubject(t.subject); setDescription(t.description ?? "");
    setPriority(t.priority); setStatus(t.status); setOpenedOn(t.openedOn); setDueOn(t.dueOn ?? ""); setResolutionNotes(t.resolutionNotes ?? "");
  };

  const save = async () => {
    const body = {
      customerId, itemId: itemId || null, serialNumber: serialNumber || null, contractRef: contractId ? null : contractRef || null, serviceContractId: contractId || null,
      subject, description: description || null, priority, status, openedOn, dueOn: dueOn || null, resolutionNotes: resolutionNotes || null,
    };
    const path = editing === "new" ? `${c.base}/crm/tickets` : `${c.base}/crm/tickets/${(editing as ServiceTicket).id}`;
    const res = await act.run(() => api<ServiceTicket>(path, { method: editing === "new" ? "POST" : "PUT", body: body }), tl("Service ticket saved."));
    if (res) { setEditing(null); reload(); }
  };

  return (
    <div className="stack">
      <PageHeader title="Service & AMC tickets" subtitle="After-sales customer support, warranty claims and AMC maintenance tracking"
        actions={c.has("sales.create") && <Button variant="primary" onClick={openNew}>{tl("New ticket")}</Button>} />
      {error && <Alert>{error}</Alert>}
      {act.error && <Alert>{act.error}</Alert>}
      {act.notice && <Alert kind="success">{act.notice}</Alert>}

      <div className="row gap-sm">
        {["", "Open", "InProgress", "Resolved", "Closed"].map((s) => (
          <Button key={s || "all"} variant={statusFilter === s ? "primary" : "secondary"} onClick={() => setStatusFilter(s)}>{s ? words(s) : tl("All")}</Button>
        ))}
      </div>

      {loading ? <Loading /> : (
        <div className="card"><div className="table-wrap"><table className="table">
          <thead><tr><th>{tl("Ticket #")}</th><th>{tl("Opened")}</th><th>{tl("Customer")}</th><th>{tl("Subject")}</th><th>{tl("Item / Serial")}</th><th>{tl("AMC / Contract")}</th><th>{tl("Priority")}</th><th>{tl("Status")}</th><th /></tr></thead>
          <tbody>
            {(tickets ?? []).length === 0 ? <tr><td colSpan={9} className="muted">{tl("No service tickets found.")}</td></tr> : (tickets ?? []).map((t) => (
              <tr key={t.id}>
                <td className="mono">{t.number}</td>
                <td>{date(t.openedOn)}</td>
                <td>{t.customerName}</td>
                <td><strong>{t.subject}</strong>{t.resolutionNotes && <div className="small muted">{t.resolutionNotes}</div>}</td>
                <td className="small mono">{[t.itemCode, t.serialNumber].filter(Boolean).join(" / ") || "—"}</td>
                <td className="small">{t.contractRef ?? "—"}</td>
                <td><Badge tone={t.priority === "Urgent" || t.priority === "High" ? "bad" : t.priority === "Medium" ? "warn" : "neutral"}>{t.priority}</Badge></td>
                <td><Badge tone={t.status === "Resolved" || t.status === "Closed" ? "good" : "info"}>{tl(words(t.status))}</Badge></td>
                <td className="num">{c.has("sales.create") && <Button variant="ghost" onClick={() => openEdit(t)}>{tl("Edit")}</Button>}</td>
              </tr>
            ))}
          </tbody>
        </table></div></div>
      )}

      <Modal title={editing === "new" ? tl("New service ticket") : tl("Update service ticket")} open={editing !== null} onClose={() => setEditing(null)}
        footer={<><Button onClick={() => setEditing(null)}>{tl("Cancel")}</Button><Button variant="primary" busy={act.busy} onClick={() => void save()}>{tl("Save")}</Button></>}>
        <div className="grid grid-2">
          <Field label="Customer" required>
            <select value={customerId} onChange={(e) => setCustomerId(e.target.value)}>
              <option value="">{tl("Select customer…")}</option>
              {customers.map((x) => <option key={x.id} value={x.id}>{x.code} · {x.name}</option>)}
            </select>
          </Field>
          <Field label="Item (optional)">
            <select value={itemId} onChange={(e) => setItemId(e.target.value)}>
              <option value="">{tl("None")}</option>
              {items.map((x) => <option key={x.id} value={x.id}>{x.code} · {x.name}</option>)}
            </select>
          </Field>
          <Field label="Serial number"><input value={serialNumber} onChange={(e) => setSerialNumber(e.target.value)} /></Field>
          <Field label="Under contract" hint={contractId ? tl("Uses one of the contract's visits") : covering.length ? tl("{length} active contract(s) cover this", { length: covering.length }) : tl("No active contract covers this")}>
            <select aria-label={tl("Under contract")} value={contractId} onChange={(e) => setContractId(e.target.value)}>
              <option value="">{tl("None (chargeable)")}</option>
              {contractId && !covering.some((x) => x.id === contractId) && <option value={contractId}>{contractRef || tl("Current contract")}</option>}
              {covering.map((x) => <option key={x.id} value={x.id}>{x.number}{" "}· {tl("{kind} to {endDate}", { kind: tl(CONTRACT_KIND[x.kind]), endDate: date(x.endDate) })}{x.visitsLeft !== null ? tl(" · {visitsLeft} visits left", { visitsLeft: x.visitsLeft }) : ""}</option>)}
            </select>
          </Field>
          {!contractId && <Field label="Other contract ref"><input value={contractRef} onChange={(e) => setContractRef(e.target.value)} placeholder={tl("Supplier warranty no.")} /></Field>}
          <Field label="Subject" required wide><input value={subject} onChange={(e) => setSubject(e.target.value)} /></Field>
          <Field label="Priority"><select value={priority} onChange={(e) => setPriority(e.target.value as TicketPriority)}><option value="Low">{tl("Low")}</option><option value="Medium">{tl("Medium")}</option><option value="High">{tl("High")}</option><option value="Urgent">{tl("Urgent")}</option></select></Field>
          <Field label="Status"><select value={status} onChange={(e) => setStatus(e.target.value as TicketStatus)}><option value="Open">{tl("Open")}</option><option value="InProgress">{tl("In progress")}</option><option value="Resolved">{tl("Resolved")}</option><option value="Closed">{tl("Closed")}</option></select></Field>
          <Field label="Opened on"><input type="date" value={openedOn} onChange={(e) => setOpenedOn(e.target.value)} /></Field>
          <Field label="Due on"><input type="date" value={dueOn} onChange={(e) => setDueOn(e.target.value)} /></Field>
          <Field label="Description" wide><textarea rows={2} value={description} onChange={(e) => setDescription(e.target.value)} /></Field>
          <Field label="Resolution notes" wide><textarea rows={2} value={resolutionNotes} onChange={(e) => setResolutionNotes(e.target.value)} /></Field>
        </div>
      </Modal>
    </div>
  );
}
