"use client";
import Link from "@/components/Link";
import { useParams } from "next/navigation";
import { useEffect, useState } from "react";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, dateTime, money } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { AssetCondition, AssetVerification, AssetVerificationResult } from "@/lib/types";
import { Alert, Button, Field, Loading, Modal, PageHeader, StatusBadge } from "@/components/ui";
import { useT } from "@/lib/i18n";

type Edit = { result: AssetVerificationResult; condition: AssetCondition | ""; foundLocation: string; remarks: string };

export default function AssetVerificationPage() {
  const tl = useT();
  const c = useCompany();
  const { id } = useParams<{ id: string }>();
  const { data: v, error, loading, setData } = useApi<AssetVerification>(`${c.base}/asset-verifications/${id}`);
  const [edits, setEdits] = useState<Record<string, Edit>>({});
  const [cancelOpen, setCancelOpen] = useState(false);
  const [reason, setReason] = useState("");
  const act = useAction();

  useEffect(() => {
    if (!v) return;
    setEdits(Object.fromEntries(v.lines.map((l) => [l.id, { result: l.result, condition: l.condition ?? "", foundLocation: l.foundLocation ?? "", remarks: l.remarks ?? "" }])));
  }, [v]);

  if (loading && !v) return <Loading />;
  if (!v) return <Alert>{error}</Alert>;
  const open = v.status === "Open" && c.has("assets.manage");
  const changed = v.lines.filter((l) => {
    const e = edits[l.id];
    return e && (e.result !== l.result || (e.condition || null) !== l.condition || (e.foundLocation || null) !== (l.foundLocation ?? (e.result === "Found" ? l.expectedLocation : null)) || (e.remarks || null) !== l.remarks);
  });
  const set = (lineId: string, patch: Partial<Edit>) => setEdits((m) => ({ ...m, [lineId]: { ...m[lineId], ...patch } }));

  const save = () => void act.run(async () => {
    const missing = changed.find((l) => edits[l.id].result === "Found" && !edits[l.id].condition);
    if (missing) throw new Error(tl("{assetCode}: choose the condition.", { assetCode: missing.assetCode }));
    const r = await api<AssetVerification>(`${c.base}/asset-verifications/${v.id}/results`, {
      method: "PUT", body: { lines: changed.map((l) => {
        const e = edits[l.id];
        return { lineId: l.id, result: e.result, condition: e.result === "Found" ? e.condition : null, foundLocation: e.result === "Found" ? e.foundLocation || null : null, remarks: e.remarks || null };
      }) },
    });
    setData(r);
  }, tl("Results saved."));
  const complete = () => void act.run(async () => setData(await api<AssetVerification>(`${c.base}/asset-verifications/${v.id}/complete`, { method: "POST" })), tl("Verification completed."));
  const cancel = () => void act.run(async () => {
    setData(await api<AssetVerification>(`${c.base}/asset-verifications/${v.id}/cancel`, { method: "POST", body: { reason } }));
    setCancelOpen(false);
  });

  const s = v.summary;
  return (
    <>
      <PageHeader title={tl("Asset verification {number}", { number: v.number })} subtitle={<>{v.branchName} · {v.location ?? tl("whole branch")} · {date(v.verificationDate)} · <StatusBadge status={v.status} /></>}
        actions={open && <>
          <Button variant="primary" busy={act.busy} disabled={changed.length === 0} onClick={save}>{tl("Save results")}{changed.length ? ` (${changed.length})` : ""}</Button>
          <Button busy={act.busy} disabled={s.pending > 0 || changed.length > 0} onClick={complete}>{tl("Complete")}</Button>
          <Button variant="danger" onClick={() => setCancelOpen(true)}>{tl("Cancel")}</Button>
        </>} />
      <Alert kind="success">{act.notice}</Alert>
      <Alert>{act.error}</Alert>
      {v.status === "Completed" && <Alert kind="info">{tl("Completed {date}. Follow up discrepancies on each asset (transfer, impairment or disposal) — nothing was posted by this sheet.", { date: v.completedAt ? dateTime(v.completedAt) : "" })}</Alert>}
      {v.status === "Cancelled" && <Alert kind="warning">{tl("Cancelled:")}{" "}{v.cancelReason}</Alert>}
      <div className="grid grid-4" data-testid="verification-summary">
        <div className="stat card"><div className="stat-label">{tl("Assets")}</div><div className="stat-value">{s.total}</div>{s.pending > 0 && <div className="stat-sub">{s.pending}{" "}{tl("to check")}</div>}</div>
        <div className="stat card"><div className="stat-label">{tl("Not found")}</div><div className="stat-value" data-testid="not-found">{s.notFound}</div><div className="stat-sub">{money(s.notFoundNetBookValue)}{" "}{tl("book value")}</div></div>
        <div className="stat card"><div className="stat-label">{tl("Damaged / idle / obsolete")}</div><div className="stat-value">{s.notGood}</div></div>
        <div className="stat card"><div className="stat-label">{tl("Found elsewhere")}</div><div className="stat-value">{s.locationMismatch}</div></div>
      </div>
      <div className="card"><div className="table-wrap"><table data-testid="verification-lines">
        <thead><tr><th>#</th><th>{tl("Asset")}</th><th>{tl("Expected at")}</th><th className="num">{tl("Book value")}</th><th>{tl("Result")}</th><th>{tl("Condition")}</th><th>{tl("Found at")}</th><th>{tl("Remarks")}</th></tr></thead>
        <tbody>{v.lines.map((l) => {
          const e = edits[l.id] ?? { result: l.result, condition: l.condition ?? "", foundLocation: l.foundLocation ?? "", remarks: l.remarks ?? "" };
          return (
            <tr key={l.id} data-testid={`line-${l.assetCode}`}>
              <td className="muted">{l.lineNo}</td>
              <td><Link className="mono" href={`${c.path}/assets/${l.assetId}`}>{l.assetCode}</Link> {l.assetName}{l.serialNumber && <div className="muted small">S/N {l.serialNumber}</div>}</td>
              <td>{l.expectedLocation ?? "—"}{l.expectedCustodianName && <div className="muted small">{l.expectedCustodianName}</div>}</td>
              <td className="num">{money(l.netBookValue)}</td>
              {open ? <>
                <td><select aria-label={tl("{assetCode} result", { assetCode: l.assetCode })} value={e.result} onChange={(ev) => set(l.id, { result: ev.target.value as AssetVerificationResult })}>
                  <option value="Pending">{tl("To check")}</option><option value="Found">{tl("Found")}</option><option value="NotFound">{tl("Not found")}</option></select></td>
                <td>{e.result === "Found" && <select aria-label={tl("{assetCode} condition", { assetCode: l.assetCode })} value={e.condition} onChange={(ev) => set(l.id, { condition: ev.target.value as AssetCondition })}>
                  <option value="">{tl("Choose…")}</option><option value="Good">{tl("Good")}</option><option value="Damaged">{tl("Damaged")}</option><option value="Idle">{tl("Idle")}</option><option value="Obsolete">{tl("Obsolete")}</option></select>}</td>
                <td>{e.result === "Found" && <input aria-label={tl("{assetCode} found at", { assetCode: l.assetCode })} value={e.foundLocation} placeholder={l.expectedLocation ?? ""} maxLength={200} onChange={(ev) => set(l.id, { foundLocation: ev.target.value })} />}</td>
                <td><input aria-label={tl("{assetCode} remarks", { assetCode: l.assetCode })} value={e.remarks} maxLength={500} onChange={(ev) => set(l.id, { remarks: ev.target.value })} /></td>
              </> : <>
                <td><StatusBadge status={l.result === "NotFound" ? "Lost" : l.result} /></td><td>{l.condition ? tl(l.condition) : ""}</td>
                <td className={l.locationMismatch ? "text-bad" : ""}>{l.foundLocation ?? ""}</td><td className="small">{l.remarks}</td>
              </>}
            </tr>);
        })}</tbody>
      </table></div></div>
      <Modal title="Cancel verification" open={cancelOpen} onClose={() => setCancelOpen(false)}
        footer={<Button variant="danger" busy={act.busy} disabled={!reason.trim()} onClick={cancel}>{tl("Cancel verification")}</Button>}>
        <Field label="Reason"><input value={reason} maxLength={500} onChange={(e) => setReason(e.target.value)} /></Field>
      </Modal>
    </>
  );
}
