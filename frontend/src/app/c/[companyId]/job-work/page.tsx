"use client";
import { useState } from "react";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, fyRange, money, words } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { Itc04Report, JobWorkMaterialKind, JobWorkOrder } from "@/lib/phase12Types";
import type { Item, Paged, Supplier, Warehouse } from "@/lib/types";
import { Alert, Button, Field, Loading, Modal, PageHeader, StatusBadge } from "@/components/ui";
import { ExportButtons } from "@/components/ExportButtons";
import { useT } from "@/lib/i18n";

const today = () => new Date().toISOString().slice(0, 10);

export default function JobWorkPage() {
  const tl = useT();
  const c = useCompany();
  const def = fyRange(c.company.financialYearStartMonth);
  const [tab, setTab] = useState<"orders" | "itc04">("orders");
  const [from, setFrom] = useState(def.from);
  const [to, setTo] = useState(def.to);
  const { data: orders, loading, error, reload } = useApi<JobWorkOrder[]>(`${c.base}/job-work`);
  const { data: itc04, reload: reloadItc } = useApi<Itc04Report>(
    tab === "itc04" ? `${c.base}/job-work/itc04?from=${from}&to=${to}` : null
  );
  // Only the new-challan form needs the suppliers; most people who read this page may not see them.
  const { data: suppliers } = useApi<Paged<Supplier>>(c.has("inventory.adjust") && c.has("suppliers.view") ? `${c.base}/suppliers?pageSize=200` : null);
  const { data: warehouses } = useApi<Warehouse[]>(`${c.base}/warehouses`);
  const { data: items } = useApi<Paged<Item>>(`${c.base}/items?pageSize=200`);

  const [showNew, setShowNew] = useState(false);
  const [branchId, setBranchId] = useState(c.branches[0]?.id ?? "");
  const [supplierId, setSupplierId] = useState("");
  const [sourceWarehouseId, setSourceWarehouseId] = useState("");
  const [targetWarehouseId, setTargetWarehouseId] = useState("");
  const [finishedItemId, setFinishedItemId] = useState("");
  const [rawItemId, setRawItemId] = useState("");
  const [rawQty, setRawQty] = useState("10");
  const [plannedOutputQty, setPlannedOutputQty] = useState("10");
  const [dispatchDate, setDispatchDate] = useState(today());
  const [materialKind, setMaterialKind] = useState<JobWorkMaterialKind>("Input");
  const [notes, setNotes] = useState("");

  const [recvTarget, setRecvTarget] = useState<JobWorkOrder | null>(null);
  const [recvDate, setRecvDate] = useState(today());
  const [recvQty, setRecvQty] = useState("");
  const [scrapQty, setScrapQty] = useState("0");
  const [procCharges, setProcCharges] = useState("0");
  const [recvNotes, setRecvNotes] = useState("");
  const act = useAction();

  const stockItems = (items?.items ?? []).filter((i) => i.type === "Stock" && i.isActive);
  const activeWhs = (warehouses ?? []).filter((w) => w.isActive);

  const createChallan = () => act.run(async () => {
    const whSrc = sourceWarehouseId || activeWhs[0]?.id || "";
    const whTgt = targetWarehouseId || activeWhs[0]?.id || "";
    await api(`${c.base}/job-work`, {
      method: "POST",
      body: {
        branchId: branchId || c.branches[0]?.id,
        supplierId, sourceWarehouseId: whSrc, targetWarehouseId: whTgt,
        finishedItemId, plannedOutputQty: Number(plannedOutputQty),
        dispatchDate, materialKind, notes: notes || null,
        lines: [{ itemId: rawItemId, quantity: Number(rawQty) }],
      },
    });
    setShowNew(false);
    await reload();
  }, tl("Job work challan created."));

  const dispatch = (id: string) => act.run(async () => {
    await api(`${c.base}/job-work/${id}/dispatch`, { method: "POST", body: {} });
    await reload();
  }, tl("Materials dispatched to job worker (posted to 1149 Stock with Job Worker)."));

  const receive = () => act.run(async () => {
    if (!recvTarget) return;
    await api(`${c.base}/job-work/${recvTarget.id}/receive`, {
      method: "POST",
      body: {
        receiptDate: recvDate, receivedQuantity: Number(recvQty), scrapQuantity: Number(scrapQty),
        processingCharges: Number(procCharges), notes: recvNotes || null,
      },
    });
    setRecvTarget(null);
    await reload();
    if (tab === "itc04") await reloadItc();
  }, tl("Processed goods received from job worker."));

  return (
    <>
      <PageHeader title="Job Work & GST ITC-04" subtitle="Subcontracting material dispatch (Sec 143), finished goods receipt, and ITC-04 register"
        actions={<>
          <Button variant={tab === "orders" ? "primary" : "ghost"} onClick={() => setTab("orders")}>{tl("Job Work Challans")}</Button>
          <Button variant={tab === "itc04" ? "primary" : "ghost"} onClick={() => setTab("itc04")}>{tl("GST ITC-04 Register")}</Button>
          {c.has("inventory.adjust") && <Button variant="primary" onClick={() => setShowNew(true)}>{tl("New Challan")}</Button>}
        </>} />
      <Alert kind="error">{error ?? act.error}</Alert>
      <Alert kind="success">{act.notice}</Alert>

      {tab === "orders" ? (
        loading && !orders ? <Loading /> : (
          <div className="card"><div className="table-wrap"><table>
            <thead><tr><th>{tl("Challan #")}</th><th>{tl("Date")}</th><th>{tl("Job Worker")}</th><th>{tl("Finished Item")}</th><th className="num">{tl("Output")}</th>
              <th className="num">{tl("Dispatched")}</th><th className="num">{tl("Received")}</th><th>{tl("Return By")}</th><th>{tl("Status")}</th><th></th></tr></thead>
            <tbody>
              {(orders ?? []).map((o) => (
                <tr key={o.id}>
                  <td className="mono">{o.number}</td>
                  <td>{date(o.dispatchDate)}</td>
                  <td>{o.supplierName}</td>
                  <td>{o.finishedItemCode} · {o.finishedItemName}</td>
                  <td className="num">{o.receivedOutputQty} / {o.plannedOutputQty}</td>
                  <td className="num">{money(o.totalDispatchedCost)}</td>
                  <td className="num">{money(o.totalReceivedCost)}</td>
                  <td>{date(o.statutoryReturnBy)} {o.isOverdue && <span className="badge badge-danger">{tl("Overdue")}</span>}</td>
                  <td><StatusBadge status={o.status} /></td>
                  <td className="btn-row">
                    {o.status === "Draft" && c.has("inventory.adjust") && (
                      <Button variant="primary" busy={act.busy} onClick={() => void dispatch(o.id)}>{tl("Dispatch")}</Button>
                    )}
                    {(o.status === "Dispatched" || o.status === "PartiallyReceived") && c.has("inventory.adjust") && (
                      <Button variant="primary" onClick={() => {
                        setRecvTarget(o);
                        setRecvQty(String(o.plannedOutputQty - o.receivedOutputQty));
                        setScrapQty("0"); setProcCharges("0"); setRecvNotes("");
                      }}>{tl("Receive")}</Button>
                    )}
                  </td>
                </tr>
              ))}
              {(orders ?? []).length === 0 && <tr><td colSpan={10} className="muted">{tl("No job work challans yet.")}</td></tr>}
            </tbody>
          </table></div></div>
        )
      ) : (
        <>
          <div className="card" style={{ marginBottom: 16 }}><div className="card-body">
            <div className="grid grid-3" style={{ alignItems: "end" }}>
              <Field label="From"><input type="date" value={from} onChange={(e) => setFrom(e.target.value)} /></Field>
              <Field label="To"><input type="date" value={to} onChange={(e) => setTo(e.target.value)} /></Field>
              <div><ExportButtons path={`${c.base}/job-work/itc04?from=${from}&to=${to}`} name={`gst-itc04_${from}_${to}`} /></div>
            </div>
          </div></div>
          {itc04 && (
            <>
              <div className="grid grid-4" style={{ marginBottom: 16 }}>
                <div className="card"><div className="card-body"><div className="muted small">{tl("Challans")}</div><strong>{itc04.totalChallans}</strong></div></div>
                <div className="card"><div className="card-body"><div className="muted small">{tl("Overdue (>1yr/3yr)")}</div><strong>{itc04.overdueChallans}</strong></div></div>
                <div className="card"><div className="card-body"><div className="muted small">{tl("Dispatched Value")}</div><strong>{money(itc04.totalDispatchedValue)}</strong></div></div>
                <div className="card"><div className="card-body"><div className="muted small">{tl("Pending with Job Workers")}</div><strong>{money(itc04.pendingValueWithJobWorkers)}</strong></div></div>
              </div>
              <div className="card"><div className="table-wrap"><table>
                <thead><tr><th>{tl("Challan")}</th><th>{tl("Dispatch")}</th><th>{tl("Job Worker")}</th><th>{tl("GSTIN")}</th><th>{tl("Kind")}</th><th>{tl("Return By")}</th><th>{tl("Finished Item")}</th>
                  <th className="num">{tl("Dispatched")}</th><th className="num">{tl("Pending Qty")}</th><th className="num">{tl("Received")}</th><th>{tl("Status")}</th></tr></thead>
                <tbody>
                  {itc04.rows.map((r) => (
                    <tr key={r.challanNumber}>
                      <td className="mono">{r.challanNumber}</td><td>{date(r.dispatchDate)}</td><td>{r.jobWorkerName}</td>
                      <td className="mono">{r.jobWorkerGstin ?? "—"}</td><td>{tl(words(r.materialKind))}</td>
                      <td>{date(r.statutoryReturnBy)} {r.isOverdue && <span className="badge badge-danger">{tl("Overdue")}</span>}</td>
                      <td>{r.finishedItem}</td><td className="num">{money(r.dispatchedValue)}</td>
                      <td className="num">{r.pendingOutputQty}</td><td className="num">{money(r.receivedValue)}</td>
                      <td><StatusBadge status={r.status} /></td>
                    </tr>
                  ))}
                  {itc04.rows.length === 0 && <tr><td colSpan={11} className="muted">{tl("No job work dispatches in this period.")}</td></tr>}
                </tbody>
              </table></div></div>
            </>
          )}
        </>
      )}

      <Modal open={showNew} title="New Job Work Challan (Sec 143)" onClose={() => setShowNew(false)}>
        <div className="grid grid-2">
          <Field label="Branch">
            <select value={branchId} onChange={(e) => setBranchId(e.target.value)}>
              {c.branches.map((b) => <option key={b.id} value={b.id}>{b.code} · {b.name}</option>)}
            </select>
          </Field>
          <Field label="Job Worker (Supplier)" required>
            <select value={supplierId} onChange={(e) => setSupplierId(e.target.value)}>
              <option value="">{tl("Select job worker…")}</option>
              {(suppliers?.items ?? []).map((s) => <option key={s.id} value={s.id}>{s.code} · {s.name}</option>)}
            </select>
          </Field>
          <Field label="Source Warehouse">
            <select value={sourceWarehouseId || activeWhs[0]?.id || ""} onChange={(e) => setSourceWarehouseId(e.target.value)}>
              {activeWhs.map((w) => <option key={w.id} value={w.id}>{w.code} · {w.name}</option>)}
            </select>
          </Field>
          <Field label="Target Warehouse">
            <select value={targetWarehouseId || activeWhs[0]?.id || ""} onChange={(e) => setTargetWarehouseId(e.target.value)}>
              {activeWhs.map((w) => <option key={w.id} value={w.id}>{w.code} · {w.name}</option>)}
            </select>
          </Field>
          <Field label="Input Raw Material" required>
            <select value={rawItemId} onChange={(e) => setRawItemId(e.target.value)}>
              <option value="">{tl("Select input item…")}</option>
              {stockItems.map((i) => <option key={i.id} value={i.id}>{i.code} · {i.name}</option>)}
            </select>
          </Field>
          <Field label="Input Quantity" required><input type="number" step="0.001" value={rawQty} onChange={(e) => setRawQty(e.target.value)} /></Field>
          <Field label="Finished Output Item" required>
            <select value={finishedItemId} onChange={(e) => setFinishedItemId(e.target.value)}>
              <option value="">{tl("Select finished item…")}</option>
              {stockItems.map((i) => <option key={i.id} value={i.id}>{i.code} · {i.name}</option>)}
            </select>
          </Field>
          <Field label="Planned Output Qty" required><input type="number" step="0.001" value={plannedOutputQty} onChange={(e) => setPlannedOutputQty(e.target.value)} /></Field>
          <Field label="Dispatch Date"><input type="date" value={dispatchDate} onChange={(e) => setDispatchDate(e.target.value)} /></Field>
          <Field label="Material Kind (Sec 143)">
            <select value={materialKind} onChange={(e) => setMaterialKind(e.target.value as JobWorkMaterialKind)}>
              <option value="Input">{tl("Input (1 year return limit)")}</option>
              <option value="CapitalGoods">{tl("Capital Goods (3 year return limit)")}</option>
            </select>
          </Field>
        </div>
        <Field label="Notes"><input value={notes} onChange={(e) => setNotes(e.target.value)} /></Field>
        <div className="btn-row" style={{ marginTop: 12 }}>
          <Button variant="primary" busy={act.busy} disabled={!supplierId || !rawItemId || !finishedItemId} onClick={() => void createChallan()}>{tl("Create Challan")}</Button>
          <Button variant="ghost" onClick={() => setShowNew(false)}>{tl("Cancel")}</Button>
        </div>
      </Modal>

      <Modal open={!!recvTarget} title={tl("Receive Goods · {number}", { number: recvTarget?.number ?? "" })} onClose={() => setRecvTarget(null)}>
        <div className="grid grid-2">
          <Field label="Receipt Date"><input type="date" value={recvDate} onChange={(e) => setRecvDate(e.target.value)} /></Field>
          <Field label="Received Quantity" required><input type="number" step="0.001" value={recvQty} onChange={(e) => setRecvQty(e.target.value)} /></Field>
          <Field label="Scrap Quantity"><input type="number" step="0.001" value={scrapQty} onChange={(e) => setScrapQty(e.target.value)} /></Field>
          <Field label="Processing Charges (₹)"><input type="number" step="0.01" value={procCharges} onChange={(e) => setProcCharges(e.target.value)} /></Field>
        </div>
        <Field label="Notes"><input value={recvNotes} onChange={(e) => setRecvNotes(e.target.value)} /></Field>
        <div className="btn-row" style={{ marginTop: 12 }}>
          <Button variant="primary" busy={act.busy} onClick={() => void receive()}>{tl("Record Receipt")}</Button>
          <Button variant="ghost" onClick={() => setRecvTarget(null)}>{tl("Cancel")}</Button>
        </div>
      </Modal>
    </>
  );
}
