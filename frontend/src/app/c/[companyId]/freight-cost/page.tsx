"use client";
import { useState } from "react";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money, todayIso } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { FreightCost } from "@/lib/phase3bTypes";
import { Alert, Empty, Loading, PageHeader } from "@/components/ui";

const sixMonthsAgo = () => { const d = new Date(); d.setDate(1); d.setMonth(d.getMonth() - 5); return d.toISOString().slice(0, 10); };

/** 17 Freight & transport cost: shipment freight plus trip fuel, toll and other costs, by month, carrier and vehicle. */
export default function FreightCostPage() {
  const c = useCompany();
  const [from, setFrom] = useState(sixMonthsAgo());
  const [to, setTo] = useState(todayIso());
  const { data, error, loading } = useApi<FreightCost>(`${c.base}/transport/freight-cost${qs({ from, to })}`);
  return (
    <>
      <PageHeader title="Freight & transport cost" subtitle="Recorded freight and trip running costs" />
      <div className="filters"><label>From <input aria-label="From" type="date" value={from} onChange={(e) => setFrom(e.target.value)} /></label>
        <label>To <input aria-label="To" type="date" value={to} onChange={(e) => setTo(e.target.value)} /></label></div>
      <Alert>{error}</Alert>
      {loading && !data ? <Loading /> : data && (
        <>
          <div className="grid grid-4" data-testid="freight-totals">
            <div className="card stat"><div className="stat-label">Freight</div><div className="stat-value">₹{money(data.freight)}</div></div>
            <div className="card stat"><div className="stat-label">Fuel</div><div className="stat-value">₹{money(data.fuel)}</div></div>
            <div className="card stat"><div className="stat-label">Toll & other</div><div className="stat-value">₹{money(data.tollAndOther)}</div></div>
            <div className="card stat"><div className="stat-label">Total</div><div className="stat-value">₹{money(data.total)}</div></div>
          </div>
          <div className="card"><div className="card-head"><h2>By month</h2></div><div className="table-wrap"><table data-testid="freight-months">
            <thead><tr><th>Month</th><th className="num">Shipments</th><th className="num">Freight</th><th className="num">Trips</th><th className="num">Fuel</th><th className="num">Toll & other</th><th className="num">Total</th></tr></thead>
            <tbody>{data.months.map((m) => (
              <tr key={m.month}><td>{m.month}</td><td className="num">{m.shipments}</td><td className="num">{money(m.freight)}</td><td className="num">{m.trips}</td>
                <td className="num">{money(m.fuel)}</td><td className="num">{money(m.tollAndOther)}</td><td className="num">{money(m.total)}</td></tr>))}</tbody>
          </table></div></div>
          <div className="card"><div className="card-head"><h2>By carrier</h2></div>
            {data.carriers.length === 0 ? <Empty title="No shipments in this period." /> : <div className="table-wrap"><table data-testid="freight-carriers">
              <thead><tr><th>Carrier</th><th>Mode</th><th className="num">Shipments</th><th className="num">Freight</th><th className="num">Per shipment</th></tr></thead>
              <tbody>{data.carriers.map((x) => (
                <tr key={x.carrierId}><td>{x.carrierName}</td><td>{x.mode}</td><td className="num">{x.shipments}</td><td className="num">{money(x.freight)}</td>
                  <td className="num">{money(x.freightPerShipment)}</td></tr>))}</tbody>
            </table></div>}</div>
          <div className="card"><div className="card-head"><h2>By vehicle</h2></div>
            {data.vehicles.length === 0 ? <Empty title="No trips in this period." /> : <div className="table-wrap"><table data-testid="freight-vehicles">
              <thead><tr><th>Vehicle</th><th className="num">Trips</th><th className="num">Fuel</th><th className="num">Toll & other</th><th className="num">Distance (km)</th><th className="num">Cost / km</th></tr></thead>
              <tbody>{data.vehicles.map((v) => (
                <tr key={v.vehicleId ?? "none"}><td>{v.vehicle}</td><td className="num">{v.trips}</td><td className="num">{money(v.fuel)}</td><td className="num">{money(v.tollAndOther)}</td>
                  <td className="num">{v.distanceKm ?? ""}</td><td className="num">{money(v.costPerKm)}</td></tr>))}</tbody>
            </table></div>}</div>
          <p className="muted small">{data.explanation} Period {date(data.from)} – {date(data.to)}.</p>
        </>
      )}
    </>
  );
}
