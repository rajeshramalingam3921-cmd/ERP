"use client";
import { useState } from "react";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { qtyFmt as num } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { Warehouse } from "@/lib/types";
import type { BinMovementView, BinStockRow, UnbinnedStockRow, WarehouseBin } from "@/lib/phase10Types";
import { Alert, Badge, Button, Field, Loading, PageHeader, Tabs } from "@/components/ui";
import { BarcodePrintModal, type BarcodeLabelItem } from "@/components/BarcodeLabel";
import { useT } from "@/lib/i18n";

type TabId = "bins" | "putaway" | "stock" | "movements";

export default function WarehouseBinsPage() {
  const tl = useT();
  const c = useCompany();
  const [tab, setTab] = useState<TabId>("bins");
  const { data: warehouses } = useApi<Warehouse[]>(`${c.base}/warehouses`);
  const [whFilter, setWhFilter] = useState("");
  const [scanQuery, setScanQuery] = useState("");
  const [printLabels, setPrintLabels] = useState<BarcodeLabelItem[] | null>(null);
  const q = whFilter ? `?warehouseId=${whFilter}` : "";
  const { data: bins, loading, error, reload: reloadBins } = useApi<WarehouseBin[]>(`${c.base}/warehouse-bins${q}`);
  const { data: unbinned, reload: reloadUnbinned } = useApi<UnbinnedStockRow[]>(`${c.base}/warehouse-bins/unbinned${q}`);
  const { data: binStock, reload: reloadStock } = useApi<BinStockRow[]>(`${c.base}/warehouse-bins/stock${q}`);
  const { data: movements, reload: reloadMovements } = useApi<BinMovementView[]>(`${c.base}/warehouse-bins/movements${q}`);
  const act = useAction();

  const reloadAll = () => { reloadBins(); reloadUnbinned(); reloadStock(); reloadMovements(); };
  const needle = scanQuery.trim().toLowerCase();
  const visibleBins = (bins ?? []).filter((b) => !needle || b.code.toLowerCase().includes(needle) || b.warehouseCode.toLowerCase().includes(needle) || (b.zone ?? "").toLowerCase().includes(needle));
  const visibleUnbinned = (unbinned ?? []).filter((u) => !needle || u.itemCode.toLowerCase().includes(needle) || u.itemName.toLowerCase().includes(needle) || u.warehouseCode.toLowerCase().includes(needle));
  const visibleStock = (binStock ?? []).filter((s) => !needle || s.binCode.toLowerCase().includes(needle) || s.itemCode.toLowerCase().includes(needle) || s.itemName.toLowerCase().includes(needle));
  const visibleMovements = (movements ?? []).filter((m) => !needle || (m.fromBinCode ?? "").toLowerCase().includes(needle) || (m.toBinCode ?? "").toLowerCase().includes(needle) || m.itemCode.toLowerCase().includes(needle));

  const toBinLabel = (b: WarehouseBin): BarcodeLabelItem => ({
    code: b.code,
    title: `${b.warehouseCode} · ${b.code}`,
    subtitle: [b.zone, b.aisle, b.rack, b.bin].filter(Boolean).join(" / ") || undefined,
    footer: b.maxCapacity !== null ? `${tl("Max capacity")}: ${num(b.maxCapacity)}` : undefined,
  });

  // Create bin form
  const [warehouseId, setWarehouseId] = useState("");
  const [code, setCode] = useState("");
  const [zone, setZone] = useState("");
  const [aisle, setAisle] = useState("");
  const [rack, setRack] = useState("");
  const [bin, setBin] = useState("");
  const [maxCapacity, setMaxCapacity] = useState("");

  // Putaway state (per unbinned row key -> target bin & qty)
  const [putawayBin, setPutawayBin] = useState<Record<string, string>>({});
  const [putawayQty, setPutawayQty] = useState<Record<string, string>>({});

  // Bin-to-bin transfer form
  const [txSourceKey, setTxSourceKey] = useState("");
  const [txToBinId, setTxToBinId] = useState("");
  const [txQty, setTxQty] = useState("");
  const [txRef, setTxRef] = useState("");

  const create = async (e: React.FormEvent) => {
    e.preventDefault();
    const ok = await act.run(() => api(`${c.base}/warehouse-bins`, {
      method: "POST",
      body: {
        warehouseId: warehouseId || warehouses?.[0]?.id, code, zone: zone || null, aisle: aisle || null,
        rack: rack || null, bin: bin || null, maxCapacity: maxCapacity ? Number(maxCapacity) : null, isActive: true,
      },
    }), tl("Warehouse bin saved."));
    if (ok) { setCode(""); setZone(""); setAisle(""); setRack(""); setBin(""); setMaxCapacity(""); reloadAll(); }
  };

  const doPutaway = async (row: UnbinnedStockRow) => {
    const key = `${row.warehouseId}:${row.itemId}`;
    const whBins = (bins ?? []).filter((b) => b.warehouseId === row.warehouseId && b.isActive);
    const toBinId = putawayBin[key] || row.defaultBinId || whBins[0]?.id;
    const qty = Number(putawayQty[key] ?? row.unbinnedQuantity);
    if (!toBinId || !qty || qty <= 0) return;
    const ok = await act.run(() => api(`${c.base}/warehouse-bins/putaway`, {
      method: "POST",
      body: { warehouseId: row.warehouseId, itemId: row.itemId, toBinId, quantity: qty },
    }), tl("Stock put away into bin."));
    if (ok) {
      setPutawayQty((m) => { const n = { ...m }; delete n[key]; return n; });
      reloadAll();
    }
  };

  const selectedSource = (binStock ?? []).find((s) => `${s.binId}:${s.itemId}` === txSourceKey);
  const transferTargets = selectedSource
    ? (bins ?? []).filter((b) => b.warehouseId === selectedSource.warehouseId && b.isActive && b.id !== selectedSource.binId)
    : [];

  const doTransfer = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!selectedSource || !txToBinId || !Number(txQty)) return;
    const ok = await act.run(() => api(`${c.base}/warehouse-bins/transfer`, {
      method: "POST",
      body: {
        warehouseId: selectedSource.warehouseId, itemId: selectedSource.itemId,
        fromBinId: selectedSource.binId, toBinId: txToBinId, quantity: Number(txQty), reference: txRef || null,
      },
    }), tl("Bin transfer posted."));
    if (ok) { setTxQty(""); setTxRef(""); reloadAll(); }
  };

  const doPickFromBin = async (row: BinStockRow) => {
    const ok = await act.run(() => api(`${c.base}/warehouse-bins/adjust`, {
      method: "POST",
      body: { warehouseId: row.warehouseId, itemId: row.itemId, binId: row.binId, quantityDelta: -row.quantity, notes: "Released to unbinned stock" },
    }), tl("Bin stock released."));
    if (ok) reloadAll();
  };

  const canTransfer = c.has("inventory.transfer");
  const canAdjust = c.has("inventory.adjust");

  return (
    <div className="stack">
      <PageHeader title="Warehouse bins & racks" subtitle="Storage locations, bin-level stock balances, putaway queue, bin-to-bin transfers and capacity utilisation"
        actions={<Button variant="secondary" disabled={visibleBins.length === 0} onClick={() => setPrintLabels(visibleBins.filter((b) => b.isActive).map(toBinLabel))}>{tl("Print bin labels")}</Button>} />
      {error && <Alert>{error}</Alert>}
      {act.error && <Alert>{act.error}</Alert>}
      {act.notice && <Alert tone="good">{act.notice}</Alert>}

      <div className="row gap-sm" style={{ flexWrap: "wrap", justifyContent: "space-between" }}>
        <Tabs<TabId>
          value={tab}
          onChange={setTab}
          tabs={[
            { id: "bins", label: `${tl("Bins & utilisation")} (${visibleBins.length})` },
            { id: "putaway", label: `${tl("Putaway queue")} (${visibleUnbinned.length})` },
            { id: "stock", label: `${tl("Bin stock & transfer")} (${visibleStock.length})` },
            { id: "movements", label: tl("Bin movements") },
          ]}
        />
        <div className="row gap-sm" style={{ flexWrap: "wrap" }}>
          <input type="search" aria-label={tl("Scan bin or SKU")} placeholder={tl("Scan barcode / bin / SKU…")} value={scanQuery}
            onChange={(e) => setScanQuery(e.target.value)} style={{ width: 220 }} />
          <select aria-label={tl("Warehouse")} value={whFilter} onChange={(e) => setWhFilter(e.target.value)} style={{ width: "auto" }}>
            <option value="">{tl("All warehouses")}</option>
            {(warehouses ?? []).map((w) => <option key={w.id} value={w.id}>{w.code} · {w.name}</option>)}
          </select>
        </div>
      </div>

      {tab === "bins" && (
        <>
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
          {loading ? <Loading /> : (
            <div className="card"><div className="table-wrap"><table className="table">
              <thead><tr><th>{tl("Warehouse")}</th><th>{tl("Bin code")}</th><th>{tl("Zone / Aisle / Rack / Bin")}</th><th className="num">{tl("Stored qty")}</th><th className="num">{tl("Max capacity")}</th><th className="num">{tl("Utilisation")}</th><th className="num">{tl("Default items")}</th><th>{tl("Status")}</th><th /></tr></thead>
              <tbody>
                {visibleBins.length === 0 ? <tr><td colSpan={9} className="muted">{tl("No bins configured yet.")}</td></tr> : visibleBins.map((b) => (
                  <tr key={b.id}>
                    <td className="mono">{b.warehouseCode}</td>
                    <td className="mono"><strong>{b.code}</strong></td>
                    <td className="small">{[b.zone, b.aisle, b.rack, b.bin].filter(Boolean).join(" / ") || "—"}</td>
                    <td className="num">{num(b.storedQuantity)}</td>
                    <td className="num">{b.maxCapacity !== null ? num(b.maxCapacity) : "—"}</td>
                    <td className="num">
                      {b.utilisationPercent !== null ? (
                        <Badge tone={b.utilisationPercent >= 90 ? "bad" : b.utilisationPercent >= 70 ? "warn" : "good"}>{b.utilisationPercent}%</Badge>
                      ) : "—"}
                    </td>
                    <td className="num">{b.assignedItemCount}</td>
                    <td><Badge tone={b.isActive ? "good" : "neutral"}>{b.isActive ? tl("Active") : tl("Inactive")}</Badge></td>
                    <td className="num"><Button variant="ghost" onClick={() => setPrintLabels([toBinLabel(b)])}>{tl("Label")}</Button></td>
                  </tr>
                ))}
              </tbody>
            </table></div></div>
          )}
        </>
      )}

      {tab === "putaway" && (
        <div className="card">
          <div className="card-head"><h2>{tl("Unbinned stock awaiting putaway")}</h2></div>
          <div className="table-wrap"><table className="table">
            <thead><tr><th>{tl("Warehouse")}</th><th>{tl("Item")}</th><th className="num">{tl("On hand")}</th><th className="num">{tl("Binned")}</th><th className="num">{tl("Unbinned")}</th><th>{tl("Target bin")}</th><th className="num">{tl("Putaway qty")}</th><th /></tr></thead>
            <tbody>
              {visibleUnbinned.length === 0 ? (
                <tr><td colSpan={8} className="muted">{tl("All warehouse stock is placed in bins.")}</td></tr>
              ) : visibleUnbinned.map((u) => {
                const key = `${u.warehouseId}:${u.itemId}`;
                const whBins = (bins ?? []).filter((b) => b.warehouseId === u.warehouseId && b.isActive);
                const chosenBin = putawayBin[key] ?? u.defaultBinId ?? whBins[0]?.id ?? "";
                const chosenQty = putawayQty[key] ?? String(u.unbinnedQuantity);
                return (
                  <tr key={key}>
                    <td className="mono">{u.warehouseCode}</td>
                    <td><span className="mono">{u.itemCode}</span> · {u.itemName}</td>
                    <td className="num">{num(u.warehouseQuantity)}</td>
                    <td className="num">{num(u.binnedQuantity)}</td>
                    <td className="num"><strong>{num(u.unbinnedQuantity)}</strong></td>
                    <td>
                      <select aria-label={tl("Target bin")} value={chosenBin} onChange={(e) => setPutawayBin((m) => ({ ...m, [key]: e.target.value }))}>
                        {whBins.length === 0 && <option value="">{tl("No active bins")}</option>}
                        {whBins.map((b) => <option key={b.id} value={b.id}>{b.code}{b.maxCapacity ? ` (${num(b.storedQuantity)}/${num(b.maxCapacity)})` : ""}</option>)}
                      </select>
                    </td>
                    <td className="num">
                      <input type="number" step="0.001" min="0.001" max={u.unbinnedQuantity} value={chosenQty}
                        onChange={(e) => setPutawayQty((m) => ({ ...m, [key]: e.target.value }))} style={{ width: 96, textAlign: "right" }} />
                    </td>
                    <td className="num">
                      {canTransfer && <Button variant="primary" busy={act.busy} disabled={!chosenBin || !Number(chosenQty)} onClick={() => void doPutaway(u)}>{tl("Put away")}</Button>}
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table></div>
        </div>
      )}

      {tab === "stock" && (
        <>
          {canTransfer && (binStock ?? []).length > 0 && (
            <form className="card" onSubmit={(e) => void doTransfer(e)}>
              <div className="card-head"><h2>{tl("Bin-to-bin transfer")}</h2></div>
              <div className="card-body grid grid-4">
                <Field label="From bin & item" required>
                  <select value={txSourceKey} onChange={(e) => { setTxSourceKey(e.target.value); setTxToBinId(""); }} required>
                    <option value="">{tl("Select source bin stock…")}</option>
                    {(binStock ?? []).map((s) => (
                      <option key={`${s.binId}:${s.itemId}`} value={`${s.binId}:${s.itemId}`}>
                        {s.warehouseCode} / {s.binCode} · {s.itemCode} ({num(s.quantity)})
                      </option>
                    ))}
                  </select>
                </Field>
                <Field label="To bin" required>
                  <select value={txToBinId} onChange={(e) => setTxToBinId(e.target.value)} required disabled={!selectedSource}>
                    <option value="">{tl("Select destination bin…")}</option>
                    {transferTargets.map((b) => <option key={b.id} value={b.id}>{b.code}{b.maxCapacity ? ` (${num(b.storedQuantity)}/${num(b.maxCapacity)})` : ""}</option>)}
                  </select>
                </Field>
                <Field label="Quantity" required>
                  <input type="number" step="0.001" min="0.001" max={selectedSource?.quantity} value={txQty} onChange={(e) => setTxQty(e.target.value)} required />
                </Field>
                <Field label="Reference"><input value={txRef} onChange={(e) => setTxRef(e.target.value)} placeholder={tl("optional")} maxLength={60} /></Field>
                <div><Button type="submit" variant="primary" busy={act.busy} disabled={!selectedSource || !txToBinId || !Number(txQty)}>{tl("Transfer")}</Button></div>
              </div>
            </form>
          )}
          <div className="card"><div className="table-wrap"><table className="table">
            <thead><tr><th>{tl("Warehouse")}</th><th>{tl("Bin code")}</th><th>{tl("Item")}</th><th className="num">{tl("Quantity")}</th><th className="num">{tl("Bin utilisation")}</th><th /></tr></thead>
            <tbody>
              {visibleStock.length === 0 ? <tr><td colSpan={6} className="muted">{tl("No stock placed in bins yet.")}</td></tr> : visibleStock.map((s) => (
                <tr key={`${s.binId}:${s.itemId}`}>
                  <td className="mono">{s.warehouseCode}</td>
                  <td className="mono"><strong>{s.binCode}</strong></td>
                  <td><span className="mono">{s.itemCode}</span> · {s.itemName}</td>
                  <td className="num"><strong>{num(s.quantity)}</strong></td>
                  <td className="num">{s.binUtilisationPercent !== null ? `${s.binUtilisationPercent}%` : "—"}</td>
                  <td className="num">
                    {canAdjust && <Button variant="ghost" busy={act.busy} onClick={() => void doPickFromBin(s)}>{tl("Release from bin")}</Button>}
                  </td>
                </tr>
              ))}
            </tbody>
          </table></div></div>
        </>
      )}

      {tab === "movements" && (
        <div className="card"><div className="table-wrap"><table className="table">
          <thead><tr><th>{tl("Date")}</th><th>{tl("Kind")}</th><th>{tl("Warehouse")}</th><th>{tl("Item")}</th><th>{tl("From bin")}</th><th>{tl("To bin")}</th><th className="num">{tl("Quantity")}</th><th>{tl("Reference")}</th></tr></thead>
          <tbody>
            {visibleMovements.length === 0 ? <tr><td colSpan={8} className="muted">{tl("No bin movements recorded yet.")}</td></tr> : visibleMovements.map((m) => (
              <tr key={m.id}>
                <td className="mono">{m.movementDate}</td>
                <td><Badge tone={m.kind === "Putaway" ? "good" : m.kind === "Transfer" ? "info" : "neutral"}>{tl(m.kind)}</Badge></td>
                <td className="mono">{m.warehouseCode}</td>
                <td><span className="mono">{m.itemCode}</span> · {m.itemName}</td>
                <td className="mono">{m.fromBinCode ?? "—"}</td>
                <td className="mono">{m.toBinCode ?? "—"}</td>
                <td className="num">{num(m.quantity)}</td>
                <td className="small muted">{m.reference ?? m.notes ?? "—"}</td>
              </tr>
            ))}
          </tbody>
        </table></div></div>
      )}

      <BarcodePrintModal
        open={printLabels !== null}
        onClose={() => setPrintLabels(null)}
        title={tl("Warehouse bin barcode labels")}
        labels={printLabels ?? []}
        companyName={c.company?.name}
      />
    </div>
  );
}
