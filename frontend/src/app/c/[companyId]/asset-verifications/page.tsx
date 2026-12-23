"use client";
import Link from "@/components/Link";
import { useRouter } from "next/navigation";
import { useRef, useState } from "react";
import { api, newIdempotencyKey } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { AssetVerification, AssetVerificationRow } from "@/lib/types";
import { Alert, Button, Field, Loading, PageHeader, StatusBadge } from "@/components/ui";
import { useT } from "@/lib/i18n";

/** Physical verification count sheets: start one for a branch (optionally one location), then record what was found. */
export default function AssetVerificationsPage() {
  const tl = useT();
  const c = useCompany();
  const router = useRouter();
  const { data, error, loading } = useApi<AssetVerificationRow[]>(`${c.base}/asset-verifications`);
  const defaultBranch = c.branches.find((b) => b.isHeadOffice && b.isActive) ?? c.branches.find((b) => b.isActive);
  const [branchId, setBranchId] = useState(defaultBranch?.id ?? "");
  const [verificationDate, setDate] = useState(todayIso());
  const [location, setLocation] = useState("");
  const [notes, setNotes] = useState("");
  const act = useAction();
  const key = useRef(newIdempotencyKey());
  const canManage = c.has("assets.manage");

  const start = () => void act.run(async () => {
    const v = await api<AssetVerification>(`${c.base}/asset-verifications`, {
      method: "POST", body: { branchId, verificationDate, location: location || null, notes: notes || null }, headers: { "Idempotency-Key": key.current },
    });
    router.push(`${c.path}/asset-verifications/${v.id}`);
  });

  return (
    <>
      <PageHeader title="Asset verification" subtitle="Physical verification of fixed assets against the register" />
      <p className="muted small">
        {tl("Starting a sheet lists the branch's capitalised assets (or those at one location) with where they should be and their book value. Record each as found (with its condition and where it was) or not found, then complete the sheet. Nothing is posted: follow up a missing, damaged or moved asset with a transfer, impairment or disposal on the asset itself, which goes through its own approval.")}
      </p>
      {canManage && (
        <div className="card"><div className="card-body">
          <div className="form-grid">
            <Field label="Branch"><select aria-label={tl("Branch")} value={branchId} onChange={(e) => setBranchId(e.target.value)}>
              {c.branches.filter((b) => b.isActive).map((b) => <option key={b.id} value={b.id}>{b.code} · {b.name}</option>)}</select></Field>
            <Field label="Verification date"><input type="date" value={verificationDate} onChange={(e) => setDate(e.target.value)} /></Field>
            <Field label="Location" hint="Optional: only assets recorded at this location"><input value={location} maxLength={200} onChange={(e) => setLocation(e.target.value)} /></Field>
            <Field label="Notes"><input value={notes} maxLength={1000} onChange={(e) => setNotes(e.target.value)} /></Field>
          </div>
          <Alert>{act.error}</Alert>
          <Button variant="primary" busy={act.busy} disabled={!branchId} onClick={start}>{tl("Start verification")}</Button>
        </div></div>
      )}
      <Alert>{error}</Alert>
      {loading && !data ? <Loading /> : (
        <div className="card"><div className="table-wrap"><table data-testid="verifications">
          <thead><tr><th>{tl("Number")}</th><th>{tl("Date")}</th><th>{tl("Branch")}</th><th>{tl("Location")}</th><th className="num">{tl("Assets")}</th><th className="num">{tl("To check")}</th><th className="num">{tl("Not found")}</th><th>{tl("Status")}</th></tr></thead>
          <tbody>{(data ?? []).length === 0 ? <tr><td colSpan={8} className="muted">{tl("No verifications yet.")}</td></tr> : (data ?? []).map((v) => (
            <tr key={v.id}>
              <td><Link className="mono" href={`${c.path}/asset-verifications/${v.id}`}>{v.number}</Link></td><td>{date(v.verificationDate)}</td>
              <td>{v.branchName}</td><td>{v.location ?? <span className="muted">{tl("Whole branch")}</span>}</td>
              <td className="num">{v.total}</td><td className="num">{v.pending || ""}</td><td className={`num ${v.notFound ? "text-bad" : ""}`}>{v.notFound || ""}</td>
              <td><StatusBadge status={v.status} /></td>
            </tr>))}</tbody>
        </table></div></div>
      )}
    </>
  );
}
