"use client";
import Link from "@/components/Link";
import { useParams } from "next/navigation";
import { useState } from "react";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, dateTime, money, todayIso, words } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { SHIPMENT_STATUS, type Shipment } from "@/lib/enterpriseP5Types";
import { Alert, Badge, Button, Field, Loading, Modal, PageHeader } from "@/components/ui";
import { useT } from "@/lib/i18n";

export default function ShipmentPage() {
  const tl = useT();
  const { id } = useParams<{ id: string }>();
  const c = useCompany();
  const url = `${c.base}/transport/shipments/${id}`;
  const { data: s, error, loading, setData } = useApi<Shipment>(url);
  const act = useAction();
  const [pod, setPod] = useState<{ date: string; by: string; note: string } | null>(null);
  const [cancel, setCancel] = useState<string | null>(null);
  const can = c.has("sales.deliver");
  const post = (path: string, body: object | undefined, msg: string) =>
    act.run(async () => { setData(await api<Shipment>(`${url}/${path}`, { method: "POST", body })); setPod(null); setCancel(null); }, msg);
  if (loading && !s) return <Loading />;
  if (!s) return <Alert>{error}</Alert>;
  return (
    <>
      <PageHeader title={tl("Shipment {number}", { number: s.number ?? "" })} subtitle={`${s.carrierName} · ${tl(s.mode)}`}
        actions={can && <div className="row gap-sm">
          {s.status === "Planned" && <Button variant="primary" busy={act.busy} onClick={() => void post("dispatch", undefined, tl("Shipment dispatched."))}>{tl("Dispatch")}</Button>}
          {s.status === "InTransit" && <Button variant="primary" onClick={() => setPod({ date: todayIso(), by: "", note: "" })}>{tl("Record proof of delivery")}</Button>}
          {(s.status === "Planned" || s.status === "InTransit") && <Button variant="danger" onClick={() => setCancel("")}>{tl("Cancel shipment")}</Button>}
        </div>} />
      <Alert>{pod || cancel !== null ? null : act.error}</Alert>
      <Alert kind="success">{act.notice}</Alert>
      <div className="card">
        <dl className="form-grid">
          <div><dt>{tl("Status")}</dt><dd><Badge tone={SHIPMENT_STATUS[s.status].tone}>{SHIPMENT_STATUS[s.status].label}</Badge>{s.late && <> <Badge tone="warn">{tl("Late")}</Badge></>}</dd></div>
          <div><dt>{tl("Planned dispatch")}</dt><dd>{date(s.plannedDate)}</dd></div>
          <div><dt>{tl("Expected delivery")}</dt><dd>{date(s.expectedDeliveryDate)}</dd></div>
          <div><dt>{tl("Vehicle")}</dt><dd className="mono">{s.vehicleNumber ?? "—"}</dd></div>
          <div><dt>{tl("LR / docket")}</dt><dd className="mono">{s.lrNumber ?? "—"}</dd></div>
          <div><dt>{tl("Driver")}</dt><dd>{[s.driverName, s.driverPhone].filter(Boolean).join(" · ") || "—"}</dd></div>
          <div><dt>{tl("Freight")}</dt><dd>{money(s.freightAmount)} · {s.freightTerms === "Paid" ? tl("paid by us") : tl("to pay")}</dd></div>
          {s.dispatchedAt && <div><dt>{tl("Left")}</dt><dd>{dateTime(s.dispatchedAt)}</dd></div>}
          {s.deliveredOn && <div><dt>{tl("Delivered")}</dt><dd>{date(s.deliveredOn)}{" "}· {tl("received by {podReceivedBy}", { podReceivedBy: s.podReceivedBy })}</dd></div>}
        </dl>
        {s.podNote && <p><strong>{tl("Delivery note:")}</strong> {s.podNote}</p>}
        {s.cancelReason && <p><strong>{tl("Cancelled:")}</strong> {s.cancelReason}</p>}
        {s.notes && <p className="muted">{s.notes}</p>}
      </div>
      <div className="card">
        <h3>{tl("Deliveries on this shipment")}</h3>
        <div className="table-wrap"><table><thead><tr><th>{tl("Delivery")}</th><th>{tl("Date")}</th><th>{tl("Customer")}</th><th>{tl("Ship to")}</th><th>{tl("Status")}</th></tr></thead>
          <tbody>{s.deliveries.map((d) => (
            <tr key={d.deliveryId}><td className="mono"><Link href={`${c.path}/deliveries/${d.deliveryId}`}>{d.number}</Link></td><td>{date(d.deliveryDate)}</td>
              <td>{d.customerName}</td><td className="small">{d.shippingAddress ?? ""}</td><td>{tl(words(d.status))}</td></tr>))}</tbody></table></div>
      </div>
      <Modal title="Proof of delivery" open={pod !== null} onClose={() => setPod(null)}
        footer={<><Button onClick={() => setPod(null)}>{tl("Back")}</Button><Button variant="primary" busy={act.busy}
          onClick={() => pod && void post("deliver", { deliveredOn: pod.date, receivedBy: pod.by, note: pod.note || null }, tl("Delivered; every delivery on it is confirmed."))}>{tl("Confirm delivery")}</Button></>}>
        {pod && <div className="stack"><Alert>{act.error}</Alert>
          <Field label="Delivered on"><input type="date" value={pod.date} onChange={(e) => setPod({ ...pod, date: e.target.value })} /></Field>
          <Field label="Received by" required><input value={pod.by} maxLength={100} onChange={(e) => setPod({ ...pod, by: e.target.value })} /></Field>
          <Field label="Note" hint="Shortages or damage seen at delivery"><input value={pod.note} maxLength={500} onChange={(e) => setPod({ ...pod, note: e.target.value })} /></Field>
        </div>}
      </Modal>
      <Modal title="Cancel shipment" open={cancel !== null} onClose={() => setCancel(null)}
        footer={<><Button onClick={() => setCancel(null)}>{tl("Back")}</Button><Button variant="danger" busy={act.busy} onClick={() => void post("cancel", { reason: cancel ?? "" }, tl("Shipment cancelled; its deliveries can go on another shipment."))}>{tl("Cancel shipment")}</Button></>}>
        <div className="stack"><Alert>{act.error}</Alert>
          <Field label="Reason" required><input value={cancel ?? ""} maxLength={500} onChange={(e) => setCancel(e.target.value)} /></Field></div>
      </Modal>
    </>
  );
}
