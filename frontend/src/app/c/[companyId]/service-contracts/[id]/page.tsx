"use client";
import Link from "@/components/Link";
import { useParams, useRouter } from "next/navigation";
import { useState } from "react";
import { api, qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, dateTime, money } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { ServiceTicket } from "@/lib/phase11Types";
import { CONTRACT_KIND, CONTRACT_STATE, type ServiceContract } from "@/lib/enterpriseP5Types";
import { Alert, Badge, Button, Field, Loading, Modal, PageHeader } from "@/components/ui";

export default function ServiceContractPage() {
  const { id } = useParams<{ id: string }>();
  const c = useCompany();
  const router = useRouter();
  const url = `${c.base}/service-contracts/${id}`;
  const { data: x, error, loading, setData } = useApi<ServiceContract>(url);
  const tickets = useApi<ServiceTicket[]>(x ? `${c.base}/crm/tickets${qs({ customerId: x.customerId })}` : null);
  const act = useAction();
  const [cancel, setCancel] = useState<string | null>(null);
  if (loading && !x) return <Loading />;
  if (!x) return <Alert>{error}</Alert>;
  const under = (tickets.data ?? []).filter((t) => t.serviceContractId === x.id);
  const activate = () => act.run(async () => setData(await api<ServiceContract>(`${url}/activate`, { method: "POST" })), "Contract activated.");
  const renew = () => act.run(async () => {
    const n = await api<ServiceContract>(`${url}/renew`, { method: "POST" });
    router.push(`${c.path}/service-contracts/${n.id}`);
  }, "Renewal drafted for the next period.");
  const doCancel = () => act.run(async () => {
    setData(await api<ServiceContract>(`${url}/cancel`, { method: "POST", body: { reason: cancel ?? "" } })); setCancel(null);
  }, "Contract cancelled.");
  return (
    <>
      <PageHeader title={`${CONTRACT_KIND[x.kind]} ${x.number ?? ""}`} subtitle={x.customerName}
        actions={<div className="row gap-sm">
          {x.status === "Draft" && c.has("sales.approve") && <Button variant="primary" busy={act.busy} onClick={() => void activate()}>Activate</Button>}
          {x.status === "Active" && !x.renewedById && c.has("sales.create") && <Button busy={act.busy} onClick={() => void renew()}>Renew</Button>}
          {x.status !== "Cancelled" && c.has("sales.approve") && <Button variant="danger" onClick={() => setCancel("")}>Cancel contract</Button>}
        </div>} />
      <Alert>{cancel !== null ? null : act.error}</Alert>
      <Alert kind="success">{act.notice}</Alert>
      {x.status === "Draft" && <Alert kind="info">Draft: someone with sales approval, other than the person who drafted it, activates the contract.</Alert>}
      <div className="card">
        <dl className="form-grid">
          <div><dt>State</dt><dd><Badge tone={CONTRACT_STATE[x.state]}>{x.state}</Badge>{x.status === "Active" && x.daysToExpiry >= 0 && <span className="small muted"> {x.daysToExpiry} days left</span>}</dd></div>
          <div><dt>Period</dt><dd>{date(x.startDate)} – {date(x.endDate)}</dd></div>
          <div><dt>Value</dt><dd>{money(x.contractValue)}</dd></div>
          <div><dt>Visits</dt><dd>{x.visitsUsed} used{x.visitsIncluded !== null ? ` of ${x.visitsIncluded} (${x.visitsLeft} left)` : " · unlimited"}</dd></div>
          <div><dt>Response time</dt><dd>{x.responseHours ? `${x.responseHours} h` : "—"}</dd></div>
          {x.activatedAt && <div><dt>Activated</dt><dd>{dateTime(x.activatedAt)}</dd></div>}
          {x.renewedFromId && <div><dt>Renews</dt><dd><Link href={`${c.path}/service-contracts/${x.renewedFromId}`}>{x.renewedFromNumber}</Link></dd></div>}
          {x.renewedById && <div><dt>Renewed by</dt><dd><Link href={`${c.path}/service-contracts/${x.renewedById}`}>{x.renewedByNumber}</Link></dd></div>}
        </dl>
        {x.notes && <p>{x.notes}</p>}
        {x.cancelReason && <p><strong>Cancelled:</strong> {x.cancelReason}</p>}
        <p className="small muted">The contract value is for reference; bill it to the customer with a sales invoice.</p>
      </div>
      <div className="card">
        <h3>Equipment covered</h3>
        {!x.items.length ? <p className="muted">All of the customer&apos;s equipment.</p> :
          <ul>{x.items.map((i) => <li key={`${i.itemId}-${i.serialNumber}`}><strong>{i.itemCode}</strong> · {i.itemName}{i.serialNumber ? ` · serial ${i.serialNumber}` : " · all units"}</li>)}</ul>}
      </div>
      <div className="card">
        <h3>Service tickets under this contract</h3>
        {!under.length ? <p className="muted">None yet. Raise them from <Link href={`${c.path}/service-tickets`}>Service &amp; AMC</Link>.</p> :
          <div className="table-wrap"><table><thead><tr><th>Ticket</th><th>Opened</th><th>Subject</th><th>Status</th></tr></thead>
            <tbody>{under.map((t) => <tr key={t.id}><td className="mono">{t.number}</td><td>{date(t.openedOn)}</td><td>{t.subject}</td><td>{t.status}</td></tr>)}</tbody></table></div>}
      </div>
      <Modal title="Cancel contract" open={cancel !== null} onClose={() => setCancel(null)}
        footer={<><Button onClick={() => setCancel(null)}>Back</Button><Button variant="danger" busy={act.busy} onClick={() => void doCancel()}>Cancel contract</Button></>}>
        <div className="stack"><Alert>{act.error}</Alert>
          <Field label="Reason" required><input value={cancel ?? ""} maxLength={500} onChange={(e) => setCancel(e.target.value)} /></Field></div>
      </Modal>
    </>
  );
}
