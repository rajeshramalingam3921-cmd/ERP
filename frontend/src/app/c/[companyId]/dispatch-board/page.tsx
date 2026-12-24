"use client";
import Link from "@/components/Link";
import { useCompany } from "@/lib/company";
import { date, money } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { DispatchBoard } from "@/lib/phase3bTypes";
import { Alert, Badge, Loading, PageHeader } from "@/components/ui";
import { useT } from "@/lib/i18n";

/** 17 Dispatch planning board: deliveries waiting for transport, shipments planned or on the way, and trips. */
export default function DispatchBoardPage() {
  const tl = useT();
  const c = useCompany();
  const { data, error, loading } = useApi<DispatchBoard>(`${c.base}/transport/dispatch-board`);
  const canPlan = c.has("sales.deliver");
  return (
    <>
      <PageHeader title="Dispatch planning" subtitle="What is waiting to ship, what is planned and what is on the road"
        actions={canPlan ? <><Link className="btn btn-secondary" href={`${c.path}/shipments`}>{tl("Plan a shipment")}</Link>
          <Link className="btn btn-secondary" href={`${c.path}/trips`}>{tl("Plan a trip")}</Link></> : undefined} />
      <Alert>{error}</Alert>
      {loading && !data ? <Loading /> : data && (
        <>
          <div className="dispatch-board" data-testid="dispatch-board">
            <section className="card"><div className="card-head"><h2>{tl("Awaiting shipment ({count})", { count: data.awaitingShipment.length })}</h2></div>
              {data.awaitingShipment.length === 0 ? <p className="muted card-body">{tl("Nothing waiting.")}</p> : (
                <div className="table-wrap"><table>
                  <thead><tr><th>{tl("Delivery")}</th><th>{tl("Customer")}</th><th>{tl("Date")}</th><th className="num">{tl("Waiting")}</th></tr></thead>
                  <tbody>{data.awaitingShipment.map((d) => (
                    <tr key={d.id}><td className="mono">{d.number ?? ""}</td><td>{d.customerName}{d.shippingAddress && <div className="muted small">{d.shippingAddress}</div>}</td>
                      <td>{date(d.deliveryDate)}</td><td className="num">{d.ageDays > 2 ? <Badge tone="warn">{tl("{ageDays} days", { ageDays: d.ageDays })}</Badge> : tl("{ageDays} days", { ageDays: d.ageDays })}</td></tr>))}</tbody>
                </table></div>)}
            </section>
            <section className="card"><div className="card-head"><h2>{tl("Shipments ({count})", { count: data.shipments.length })}</h2></div>
              {data.shipments.length === 0 ? <p className="muted card-body">{tl("No open shipments.")}</p> : (
                <div className="table-wrap"><table>
                  <thead><tr><th>{tl("Shipment")}</th><th>{tl("Carrier")}</th><th>{tl("Planned")}</th><th>{tl("Expected")}</th><th className="num">{tl("Deliveries")}</th><th className="num">{tl("Freight")}</th><th>{tl("Status")}</th></tr></thead>
                  <tbody>{data.shipments.map((s) => (
                    <tr key={s.id}><td className="mono">{s.number ?? tl("Draft")}</td><td>{s.carrierName}{s.vehicleNumber && <div className="muted small">{s.vehicleNumber}</div>}</td>
                      <td>{date(s.plannedDate)}</td><td>{date(s.expectedDeliveryDate)}{s.late && <> <Badge tone="bad">{tl("Late")}</Badge></>}</td>
                      <td className="num">{s.deliveries}</td><td className="num">{money(s.freightAmount)}</td>
                      <td><Badge tone={s.status === "InTransit" ? "info" : "neutral"}>{s.status === "InTransit" ? tl("In transit") : tl("Planned")}</Badge>{s.onTrip && <> <Badge>{tl("On trip")}</Badge></>}</td></tr>))}</tbody>
                </table></div>)}
            </section>
            <section className="card"><div className="card-head"><h2>{tl("Trips ({count})", { count: data.trips.length })}</h2></div>
              {data.trips.length === 0 ? <p className="muted card-body">{tl("No open trips.")}</p> : (
                <div className="table-wrap"><table>
                  <thead><tr><th>{tl("Trip")}</th><th>{tl("Vehicle")}</th><th>{tl("Route")}</th><th>{tl("Planned")}</th><th className="num">{tl("Shipments")}</th><th>{tl("Status")}</th></tr></thead>
                  <tbody>{data.trips.map((t) => (
                    <tr key={t.id}><td className="mono">{t.number}</td><td>{t.vehicle ?? tl("Hired")}{t.driverName && <div className="muted small">{t.driverName}</div>}</td>
                      <td>{t.origin} → {t.destination}</td><td>{date(t.plannedDate)}</td><td className="num">{t.shipments}</td>
                      <td><Badge tone={t.status === "Dispatched" ? "info" : "neutral"}>{t.status === "Dispatched" ? tl("On the road") : tl("Planned")}</Badge></td></tr>))}</tbody>
                </table></div>)}
            </section>
          </div>
          <p className="muted small">{tl(data.explanation)}</p>
        </>
      )}
    </>
  );
}
