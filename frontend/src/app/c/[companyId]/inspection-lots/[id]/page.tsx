"use client";
import Link from "@/components/Link";
import { useParams, useRouter } from "next/navigation";
import { useEffect, useState } from "react";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, qtyFmt, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { LOT_STATUS, type InspectionLot, type Ncr } from "@/lib/enterpriseP4Types";
import { Alert, Badge, Button, Field, Loading, PageHeader } from "@/components/ui";
import { useT, rich } from "@/lib/i18n";

type Entry = { value: string; passed: string; remarks: string };

export default function InspectionLotPage() {
  const tl = useT();
  const { id } = useParams<{ id: string }>();
  const c = useCompany();
  const router = useRouter();
  const { data: lot, error, loading, reload } = useApi<InspectionLot>(`${c.base}/quality/lots/${id}`);
  const [entries, setEntries] = useState<Record<string, Entry>>({});
  const [accepted, setAccepted] = useState("");
  const [rejected, setRejected] = useState("");
  const [note, setNote] = useState("");
  const [releaseQty, setReleaseQty] = useState("");
  const [releaseNote, setReleaseNote] = useState("");
  const act = useAction();
  useEffect(() => {
    if (!lot) return;
    setEntries(Object.fromEntries(lot.characteristics.map((x) => [x.id, { value: x.measuredValue?.toString() ?? "", passed: x.passed === null ? "" : String(x.passed), remarks: x.remarks ?? "" }])));
    setAccepted(String(lot.status === "Open" ? lot.quantity : lot.acceptedQuantity)); setRejected(String(lot.status === "Open" ? 0 : lot.rejectedQuantity));
  }, [lot]);
  if (loading && !lot) return <Loading />;
  if (error || !lot) return <Alert>{error ?? tl("Inspection lot not found.")}</Alert>;
  const open = lot.status === "Open";
  const can = c.has("quality.manage");
  const results = () => ({ results: lot.characteristics.map((x) => {
    const e = entries[x.id] ?? { value: "", passed: "", remarks: "" };
    return x.kind === "Measured"
      ? { characteristicId: x.id, measuredValue: e.value.trim() === "" ? null : Number(e.value), remarks: e.remarks || null }
      : { characteristicId: x.id, passed: e.passed === "" ? null : e.passed === "true", remarks: e.remarks || null };
  }) });
  const save = () => act.run(async () => { await api(`${c.base}/quality/lots/${id}/results`, { method: "PUT", body: results() }); await reload(); }, tl("Results saved."));
  const decide = () => act.run(async () => {
    await api(`${c.base}/quality/lots/${id}/results`, { method: "PUT", body: results() });
    await api(`${c.base}/quality/lots/${id}/decision`, { method: "POST", body: { acceptedQuantity: Number(accepted), rejectedQuantity: Number(rejected), note: note || null } });
    await reload();
  }, tl("Usage decision recorded."));
  const releaseBlocked = () => act.run(async () => {
    await api(`${c.base}/quality/lots/${id}/release-blocked`, { method: "POST", body: { quantity: Number(releaseQty), note: releaseNote } });
    setReleaseQty(""); setReleaseNote(""); await reload();
  }, tl("Released from blocked stock."));
  const raiseNcr = () => act.run(async () => {
    const n = await api<Ncr>(`${c.base}/quality/ncrs`, { method: "POST", body: { inspectionLotId: lot.id, quantity: lot.rejectedQuantity || null, reportedDate: todayIso(),
      title: `${lot.itemCode}: failed ${lot.characteristics.filter((x) => x.result === "Fail").map((x) => x.name).join(", ") || "inspection"}`, severity: "Major" } });
    router.push(`${c.path}/ncrs/${n.id}`);
  });
  const st = LOT_STATUS[lot.status];
  const set = (cid: string, p: Partial<Entry>) => setEntries({ ...entries, [cid]: { ...entries[cid], ...p } });
  return (
    <>
      <PageHeader title={tl("Inspection lot {number}", { number: lot.number ?? "" })}
        subtitle={<><Badge tone={st.tone}>{st.label}</Badge>&nbsp;{lot.itemCode}{" "}· {lot.itemName}{" "}· {tl("{quantity} (sample {sampleSize})", { quantity: qtyFmt(lot.quantity), sampleSize: qtyFmt(lot.sampleSize) })}{" "}· {date(lot.inspectionDate)}
          {lot.receiptNumber && <>{" "}· {rich(tl("receipt {receiptNumber}"), { receiptNumber: <Link href={`${c.path}/goods-receipts/${lot.goodsReceiptId}`}>{lot.receiptNumber}</Link> })}</>}
          {lot.productionOrderNumber && <>{" "}· {rich(tl("order {productionOrderNumber}"), { productionOrderNumber: <Link href={`${c.path}/production-orders/${lot.productionOrderId}`}>{lot.productionOrderNumber}</Link> })}</>}</>}
        actions={can && <>
          {open && <Button busy={act.busy} onClick={() => void save()}>{tl("Save results")}</Button>}
          {lot.failed > 0 && <Button busy={act.busy} onClick={() => void raiseNcr()}>{tl("Raise non-conformance")}</Button>}
        </>} />
      <Alert kind="success">{act.notice}</Alert>
      <Alert>{act.error}</Alert>
      {lot.nonConformances.length > 0 && <Alert kind="info">{tl("Non-conformance raised:")}{" "}{lot.nonConformances.map((n, i) => <span key={n.id}>{i > 0 && ", "}<Link href={`${c.path}/ncrs/${n.id}`}>{n.number}</Link> ({tl(n.status)})</span>)}</Alert>}
      <div className="card"><div className="table-wrap"><table>
        <thead><tr><th>#</th><th>{tl("Characteristic")}</th><th>{tl("Specification")}</th><th>{tl("Result entry")}</th><th>{tl("Result")}</th><th>{tl("Remarks")}</th></tr></thead>
        <tbody>{lot.characteristics.map((x) => {
          const e = entries[x.id] ?? { value: "", passed: "", remarks: "" };
          const spec = x.kind === "PassFail" ? tl("Pass / fail") : tl("{lowerLimit} to {upperLimit} {unit}", { lowerLimit: x.lowerLimit ?? "—", upperLimit: x.upperLimit ?? "—", unit: x.unit ?? "" });
          return (
            <tr key={x.id}><td>{x.lineNo}</td><td>{x.name}</td><td>{spec}</td>
              <td>{open && can ? (x.kind === "Measured"
                ? <input aria-label={tl("{name} measured", { name: x.name })} inputMode="decimal" className="num" value={e.value} onChange={(ev) => set(x.id, { value: ev.target.value })} />
                : <select aria-label={tl("{name} result", { name: x.name })} value={e.passed} onChange={(ev) => set(x.id, { passed: ev.target.value })}><option value="">—</option><option value="true">{tl("Pass")}</option><option value="false">{tl("Fail")}</option></select>)
                : x.kind === "Measured" ? (x.measuredValue ?? "") : x.passed === null ? "" : x.passed ? tl("Pass") : tl("Fail")}</td>
              <td>{x.result === "Pending" ? <span className="muted">{tl("Pending")}</span> : <Badge tone={x.result === "Pass" ? "good" : "bad"}>{x.result}</Badge>}</td>
              <td>{open && can ? <input aria-label={tl("{name} remarks", { name: x.name })} value={e.remarks} maxLength={500} onChange={(ev) => set(x.id, { remarks: ev.target.value })} /> : x.remarks ?? ""}</td></tr>);
        })}</tbody>
      </table></div></div>
      <div className="card">
        <div className="card-head"><h2>{tl("Usage decision")}</h2></div>
        {open ? (can ? <div className="form-grid">
          <Field label="Accepted quantity"><input inputMode="decimal" value={accepted} onChange={(e) => setAccepted(e.target.value)} /></Field>
          <Field label="Rejected quantity"><input inputMode="decimal" value={rejected} onChange={(e) => setRejected(e.target.value)} /></Field>
          <Field label="Note" hint="Required to accept anything when a check failed" wide><input value={note} maxLength={500} onChange={(e) => setNote(e.target.value)} /></Field>
          <div><Button variant="primary" busy={act.busy} onClick={() => void decide()}>{tl("Record decision")}</Button></div>
        </div> : <p className="muted">{tl("Awaiting the usage decision.")}</p>)
          : <p>{rich(tl("Accepted {acceptedQuantity}, rejected {rejectedQuantity}"), { acceptedQuantity: <b>{qtyFmt(lot.acceptedQuantity)}</b>, rejectedQuantity: <b>{qtyFmt(lot.rejectedQuantity)}</b> })}{lot.decisionNote && <> — {lot.decisionNote}</>}</p>}
        <p className="small muted">{lot.warehouseId
          ? tl("Accepted quantity becomes available stock; rejected quantity is blocked. Return blocked goods with a supplier debit note, write them off with a stock issue from blocked stock, or release them below after rework.")
          : tl("This lot has no stock behind it (in-process inspection), so the decision is a quality record only.")}</p>
      </div>
      {lot.warehouseId && <div className="card">
        <div className="card-head"><h2>{tl("Stock")}</h2></div>
        <p>{rich(tl("Warehouse {warehouseCode}"), { warehouseCode: <b>{lot.warehouseCode}</b> })}{lot.automatic && <>{" "}{tl("· opened automatically on receipt")}</>}</p>
        {open && lot.heldQuantity > 0 && <p><Badge tone="warn">{tl("Quality hold")}</Badge>{" "}{tl("{heldQuantity} is in quality inspection and cannot be used until the usage decision.", { heldQuantity: qtyFmt(lot.heldQuantity) })}</p>}
        {lot.status === "Cancelled" && <p className="muted">{tl("Cancelled with its source document; its stock was reversed.")}</p>}
        {lot.blockedQuantity > 0 && <p><Badge tone="bad">{tl("Blocked")}</Badge>{" "}{tl("{blockedQuantity} rejected into blocked stock", { blockedQuantity: qtyFmt(lot.blockedQuantity) })}{lot.releasedFromBlocked > 0 && <>{tl(", {releasedFromBlocked} released since", { releasedFromBlocked: qtyFmt(lot.releasedFromBlocked) })}</>}.</p>}
        {can && lot.blockedQuantity - lot.releasedFromBlocked > 0 && <div className="form-grid">
          <Field label="Release from blocked"><input inputMode="decimal" aria-label={tl("Release quantity")} value={releaseQty} onChange={(e) => setReleaseQty(e.target.value)} /></Field>
          <Field label="Reason" hint="Use as is, or reworked and re-checked" wide><input aria-label={tl("Release reason")} value={releaseNote} maxLength={500} onChange={(e) => setReleaseNote(e.target.value)} /></Field>
          <div><Button busy={act.busy} disabled={!releaseQty || !releaseNote.trim()} onClick={() => void releaseBlocked()}>{tl("Release to available stock")}</Button></div>
        </div>}
      </div>}
    </>
  );
}
