"use client";
import { useState } from "react";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { useAction, useApi } from "@/lib/hooks";
import type { Warehouse } from "@/lib/types";
import type { WarehouseBin } from "@/lib/phase10Types";
import { Alert, Badge, Button, Field, Loading, PageHeader } from "@/components/ui";
import { useT } from "@/lib/i18n";

export default function WarehouseBinsPage() {
  const tl = useT();
  const c = useCompany();
  const { data: warehouses } = useApi<Warehouse[]>(`${c.base}/warehouses`);
  const [whFilter, setWhFilter] = useState("");
  const { data: bins, loading, error, reload } = useApi<WarehouseBin[]>(`${c.base}/warehouse-bins${whFilter ? `?warehouseId=${whFilter}` : ""}`);
  const act = useAction();

  const [warehouseId, setWarehouseId] = useState("");
  const [code, setCode] = useState("");
  const [zone, setZone] = useState("");
  const [aisle, setAisle] = useState("");
  const [rack, setRack] = useState("");
  const [bin, setBin] = useState("");
  const [maxCapacity, setMaxCapacity] = useState("");

  const create = async (e: React.FormEvent) => {
    e.preventDefault();
    const ok = await act.run(() => api(`${c.base}/warehouse-bins`, {
      method: "POST",
      body: {
        warehouseId: warehouseId || warehouses?.[0]?.id, code, zone: zone || null, aisle: aisle || null,
        rack: rack || null, bin: bin || null, maxCapacity: maxCapacity ? Number(maxCapacity) : null, isActive: true,
      },
    }), tl("Warehouse bin saved."));
    if (ok) { setCode(""); setZone(""); setAisle(""); setRack(""); setBin(""); setMaxCapacity(""); reload(); }
  };

  return (
    <div className="stack">
      <PageHeader title="Warehouse bins & racks" subtitle="SAP WM-style Zone / Aisle / Rack / Bin storage locations" />
      {error && <Alert>{error}</Alert>}
      {act.error && <Alert>{act.error}</Alert>}
      {act.notice && <Alert tone="good">{act.notice}</Alert>}

      {c.has("items.manage") && (
        <form className="card" onSubmit={(e) => void create(e)}>
          <div className="card-head"><h2>{tl("Add storage bin")}</h2></div>
          <div className="card-body grid grid-4">
            <Field label="Warehouse" required>
              <select value={warehouseId || warehouses?.[0]?.id || ""} onChange={(e) => setWarehouseId(e.target.value)} required>
                {(warehouses ?? []).map((w) => <option key={w.id} value={w.id}>{w.code} · {w.name}</option>)}
              </select>
            </Field>
            <Field label="Bin code" required><input value={code} onChange={(e) => setCode(e.target.value)} placeholder="Z1-A02-R03-B01" required /></Field>
            <Field label="Zone"><input value={zone} onChange={(e) => setZone(e.target.value)} placeholder="Z1" /></Field>
            <Field label="Aisle"><input value={aisle} onChange={(e) => setAisle(e.target.value)} placeholder="A02" /></Field>
            <Field label="Rack"><input value={rack} onChange={(e) => setRack(e.target.value)} placeholder="R03" /></Field>
            <Field label="Bin"><input value={bin} onChange={(e) => setBin(e.target.value)} placeholder="B01" /></Field>
            <Field label="Max capacity"><input type="number" step="0.001" value={maxCapacity} onChange={(e) => setMaxCapacity(e.target.value)} /></Field>
            <div style={{ alignSelf: "flex-end" }}><Button type="submit" variant="primary" busy={act.busy}>{tl("Add bin")}</Button></div>
          </div>
        </form>
      )}

      <div className="row gap-sm">
        <select value={whFilter} onChange={(e) => setWhFilter(e.target.value)} style={{ width: "auto" }}>
          <option value="">{tl("All warehouses")}</option>
          {(warehouses ?? []).map((w) => <option key={w.id} value={w.id}>{w.code} · {w.name}</option>)}
        </select>
      </div>

      {loading ? <Loading /> : (
        <div className="card"><div className="table-wrap"><table className="table">
          <thead><tr><th>{tl("Warehouse")}</th><th>{tl("Bin code")}</th><th>{tl("Zone / Aisle / Rack / Bin")}</th><th className="num">{tl("Max capacity")}</th><th className="num">{tl("Default items")}</th><th>{tl("Status")}</th></tr></thead>
          <tbody>
            {(bins ?? []).length === 0 ? <tr><td colSpan={6} className="muted">{tl("No bins configured yet.")}</td></tr> : (bins ?? []).map((b) => (
              <tr key={b.id}>
                <td className="mono">{b.warehouseCode}</td>
                <td className="mono"><strong>{b.code}</strong></td>
                <td className="small">{[b.zone, b.aisle, b.rack, b.bin].filter(Boolean).join(" / ") || "—"}</td>
                <td className="num">{b.maxCapacity ?? "—"}</td>
                <td className="num">{b.assignedItemCount}</td>
                <td><Badge tone={b.isActive ? "good" : "neutral"}>{b.isActive ? tl("Active") : tl("Inactive")}</Badge></td>
              </tr>
            ))}
          </tbody>
        </table></div></div>
      )}
    </div>
  );
}
