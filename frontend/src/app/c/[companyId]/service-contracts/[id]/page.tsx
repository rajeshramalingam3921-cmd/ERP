"use client";
import Link from "@/components/Link";
import { useParams, useRouter } from "next/navigation";
import { useState } from "react";
import { api, qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, dateTime, money, words } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { ServiceTicket } from "@/lib/phase11Types";
import { CONTRACT_KIND, CONTRACT_STATE, type ServiceContract } from "@/lib/enterpriseP5Types";
import { Alert, Badge, Button, Field, Loading, Modal, PageHeader } from "@/components/ui";
import { useT, rich } from "@/lib/i18n";

export default function ServiceContractPage() {
  const tl = useT();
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
  const activate = () => act.run(async () => setData(await api<ServiceContract>(`${url}/activate`, { method: "POST" })), tl("Contract activated."));
  const renew = () => act.run(async () => {
    const n = await api<ServiceContract>(`${url}/renew`, { method: "POST" });
    router.push(`${c.path}/service-contracts/${n.id}`);
  }, tl("Renewal drafted for the next period."));
  const doCancel = () => act.run(async () => {
    setData(await api<ServiceContract>(`${url}/cancel`, { method: "POST", body: { reason: cancel ?? "" } })); setCancel(null);
  }, tl("Contract cancelled."));
  return (
    <>
      <PageHeader title={`${tl(CONTRACT_KIND[x.kind])} ${x.number ?? ""}`} subtitle={x.customerName}
        actions={<div className="row gap-sm">
          {x.status === "Draft" && c.has("sales.approve") && <Button variant="primary" busy={act.busy} onClick={() => void activate()}>{tl("Activate")}</Button>}
          {x.status === "Active" && !x.renewedById && c.has("sales.create") && <Button busy={act.busy} onClick={() => void renew()}>{tl("Renew")}</Button>}
          {x.status !== "Cancelled" && c.has("sales.approve") && <Button variant="danger" onClick={() => setCancel("")}>{tl("Cancel contract")}</Button>}
        </div>} />
      <Alert>{cancel !== null ? null : act.error}</Alert>
      <Alert kind="success">{act.notice}</Alert>
      {x.status === "Draft" && <Alert kind="info">{tl("Draft: someone with sales approval, other than the person who drafted it, activates the contract.")}</Alert>}
      <div className="card">
        <dl className="form-grid">
          <div><dt>{tl("Status")}</dt><dd><Badge tone={CONTRACT_STATE[x.state]}>{x.state}</Badge>{x.status === "Active" && x.daysToExpiry >= 0 && <span className="small muted">{" "}{tl("{daysToExpiry} days left", { daysToExpiry: x.daysToExpiry })}</span>}</dd></div>
          <div><dt>{tl("Period")}</dt><dd>{date(x.startDate)} – {date(x.endDate)}</dd></div>
          <div><dt>{tl("Value")}</dt><dd>{money(x.contractValue)}</dd></div>
          <div><dt>{tl("Visits")}</dt><dd>{tl("{visitsUsed} used", { visitsUsed: x.visitsUsed })}{x.visitsIncluded !== null ? tl(" of {visitsIncluded} ({visitsLeft} left)", { visitsIncluded: x.visitsIncluded, visitsLeft: x.visitsLeft }) : tl(" · unlimited")}</dd></div>
          <div><dt>{tl("Response time")}</dt><dd>{x.responseHours ? `${x.responseHours} h` : "—"}</dd></div>
          {x.activatedAt && <div><dt>{tl("Activated")}</dt><dd>{dateTime(x.activatedAt)}</dd></div>}
          {x.renewedFromId && <div><dt>{tl("Renews")}</dt><dd><Link href={`${c.path}/service-contracts/${x.renewedFromId}`}>{x.renewedFromNumber}</Link></dd></div>}
          {x.renewedById && <div><dt>{tl("Renewed by")}</dt><dd><Link href={`${c.path}/service-contracts/${x.renewedById}`}>{x.renewedByNumber}</Link></dd></div>}
        </dl>
        {x.notes && <p>{x.notes}</p>}
        {x.cancelReason && <p><strong>{tl("Cancelled:")}</strong> {x.cancelReason}</p>}
        <p className="small muted">{tl("The contract value is for reference; bill it to the customer with a sales invoice.")}</p>
      </div>
      <div className="card">
        <h3>{tl("Equipment covered")}</h3>
        {!x.items.length ? <p className="muted">{tl("All of the customer's equipment.")}</p> :
          <ul>{x.items.map((i) => <li key={`${i.itemId}-${i.serialNumber}`}><strong>{i.itemCode}</strong> · {i.itemName}{i.serialNumber ? tl(" · serial {serialNumber}", { serialNumber: i.serialNumber }) : tl(" · all units")}</li>)}</ul>}
      </div>
      <div className="card">
        <h3>{tl("Service tickets under this contract")}</h3>
        {!under.length ? <p className="muted">{rich(tl("None yet. Raise them from {link}."), { link: <Link href={`${c.path}/service-tickets`}>{tl("Service & AMC")}</Link> })}</p> :
          <div className="table-wrap"><table><thead><tr><th>{tl("Ticket")}</th><th>{tl("Opened")}</th><th>{tl("Subject")}</th><th>{tl("Status")}</th></tr></thead>
            <tbody>{under.map((t) => <tr key={t.id}><td className="mono">{t.number}</td><td>{date(t.openedOn)}</td><td>{t.subject}</td><td>{tl(words(t.status))}</td></tr>)}</tbody></table></div>}
      </div>
      <Modal title="Cancel contract" open={cancel !== null} onClose={() => setCancel(null)}
        footer={<><Button onClick={() => setCancel(null)}>{tl("Back")}</Button><Button variant="danger" busy={act.busy} onClick={() => void doCancel()}>{tl("Cancel contract")}</Button></>}>
        <div className="stack"><Alert>{act.error}</Alert>
          <Field label="Reason" required><input value={cancel ?? ""} maxLength={500} onChange={(e) => setCancel(e.target.value)} /></Field></div>
      </Modal>
    </>
  );
}
