"use client";
import Link from "@/components/Link";
import { useRouter, useSearchParams } from "next/navigation";
import { Suspense, useEffect, useState } from "react";
import { api, qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, parseDecimal, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { Bom } from "@/lib/phase10Types";
import type { Item, Paged } from "@/lib/types";
import { ECO_STATUS, type Eco, type EcoStatus } from "@/lib/enterpriseP5Types";
import { Alert, Badge, Button, Empty, Field, Loading, Modal, PageHeader } from "@/components/ui";
import { BranchSelect, defaultBranchId } from "@/components/purchasing";
import { useT } from "@/lib/i18n";

type LineDraft = { componentItemId: string; quantity: string; scrapPercent: string };
type Draft = { branchId: string; bomId: string; title: string; reason: string; priority: "Normal" | "Urgent"; effectiveDate: string; output: string; lines: LineDraft[] };

function EngineeringChanges() {
  const tl = useT();
  const c = useCompany();
  const router = useRouter();
  const bomParam = useSearchParams().get("bom");
  const [status, setStatus] = useState<EcoStatus | "">("");
  const { data, error, loading } = useApi<Eco[]>(`${c.base}/engineering-changes${qs({ status: status || undefined })}`);
  const { data: boms } = useApi<Bom[]>(`${c.base}/manufacturing/boms`);
  const { data: items } = useApi<Paged<Item>>(`${c.base}/items?type=Stock&pageSize=200`);
  const [draft, setDraft] = useState<Draft | null>(null);
  const act = useAction();
  const canManage = c.has("plm.manage");

  const fromBom = (bomId: string, keep?: Partial<Draft>): Draft => {
    const b = boms?.find((x) => x.id === bomId);
    return { branchId: defaultBranchId(c.branches), bomId, title: "", reason: "", priority: "Normal", effectiveDate: todayIso(), ...keep,
      output: String(b?.outputQuantity ?? 1),
      lines: (b?.lines ?? []).map((l) => ({ componentItemId: l.componentItemId, quantity: String(l.quantity), scrapPercent: String(l.scrapPercent) })) };
  };
  useEffect(() => {
    if (bomParam && boms && canManage && draft === null) setDraft(fromBom(bomParam));
    // Open once when arriving from a BOM's versions page.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [bomParam, boms]);

  const create = () => act.run(async () => {
    if (!draft) return;
    const output = parseDecimal(draft.output, 3);
    if (output === null || output <= 0) { act.setError(tl("Output quantity must be positive with at most 3 decimals.")); return; }
    const lines = [];
    for (const l of draft.lines.filter((x) => x.componentItemId)) {
      const q = parseDecimal(l.quantity, 3), s = parseDecimal(l.scrapPercent || "0", 2);
      if (q === null || s === null) { act.setError(tl("Quantities take up to 3 decimals and scrap % up to 2.")); return; }
      lines.push({ componentItemId: l.componentItemId, quantity: q, scrapPercent: s, notes: null });
    }
    const e = await api<Eco>(`${c.base}/engineering-changes`, { method: "POST", body: { branchId: draft.branchId, bomId: draft.bomId, title: draft.title, reason: draft.reason,
      priority: draft.priority, effectiveDate: draft.effectiveDate, proposedOutputQuantity: output, lines } });
    setDraft(null);
    router.push(`${c.path}/engineering-changes/${e.id}`);
  }, tl("Engineering change drafted."));

  const stock = items?.items ?? [];
  const bom = boms?.find((b) => b.id === draft?.bomId);
  const set = (p: Partial<Draft>) => draft && setDraft({ ...draft, ...p });
  const setLine = (i: number, p: Partial<LineDraft>) => draft && setDraft({ ...draft, lines: draft.lines.map((l, j) => (j === i ? { ...l, ...p } : l)) });

  return (
    <>
      <PageHeader title="Engineering changes" subtitle="Propose BOM changes against a revision; someone other than the submitter approves before the new revision takes effect."
        actions={canManage && <Button variant="primary" disabled={!boms?.length} onClick={() => boms?.[0] && setDraft(fromBom(boms[0].id))}>{tl("New change")}</Button>} />
      <Alert>{error ?? (draft ? null : act.error)}</Alert>
      <div className="row gap-sm">
        <Field label="Status"><select value={status} onChange={(e) => setStatus(e.target.value as EcoStatus | "")}>
          <option value="">{tl("All")}</option>{(Object.keys(ECO_STATUS) as EcoStatus[]).map((s) => <option key={s} value={s}>{tl(ECO_STATUS[s].label)}</option>)}</select></Field>
      </div>
      {loading && !data ? <Loading /> : !data?.length ? <Empty title="No engineering changes yet." /> : (
        <div className="card"><div className="table-wrap"><table className="table">
          <thead><tr><th>{tl("Number")}</th><th>{tl("Title")}</th><th>{tl("BOM")}</th><th>{tl("Against")}</th><th>{tl("Priority")}</th><th>{tl("Effective")}</th><th>{tl("Status")}</th></tr></thead>
          <tbody>{data.map((e) => (
            <tr key={e.id}>
              <td className="mono"><Link href={`${c.path}/engineering-changes/${e.id}`}>{e.number ?? tl("Draft")}</Link></td>
              <td>{e.title}</td>
              <td>{e.bomCode} <span className="small muted">{e.finishedCode}</span></td>
              <td>{tl("rev {baseRevision}", { baseRevision: e.baseRevision })}{e.stale && <> <Badge tone="warn">{tl("Stale")}</Badge></>}</td>
              <td>{e.priority === "Urgent" ? <Badge tone="bad">{tl("Urgent")}</Badge> : tl("Normal")}</td>
              <td>{date(e.effectiveDate)}</td>
              <td><Badge tone={ECO_STATUS[e.status].tone}>{ECO_STATUS[e.status].label}</Badge></td>
            </tr>))}</tbody>
        </table></div></div>
      )}
      <Modal size="lg" title="New engineering change" open={draft !== null} onClose={() => setDraft(null)}
        footer={<><Button onClick={() => setDraft(null)}>{tl("Back")}</Button><Button variant="primary" busy={act.busy} onClick={() => void create()}>{tl("Save draft")}</Button></>}>
        {draft && <div className="stack"><Alert>{act.error}</Alert>
          <div className="form-grid">
            <Field label="BOM" required><select value={draft.bomId} onChange={(e) => setDraft(fromBom(e.target.value, { branchId: draft.branchId, title: draft.title, reason: draft.reason, priority: draft.priority, effectiveDate: draft.effectiveDate }))}>
              {(boms ?? []).map((b) => <option key={b.id} value={b.id}>{b.code}{" "}· {tl("{finishedCode} (rev {revision})", { finishedCode: b.finishedCode, revision: b.revision })}</option>)}</select></Field>
            <BranchSelect value={draft.branchId} onChange={(branchId) => set({ branchId })} />
            <Field label="Title" required><input value={draft.title} maxLength={200} onChange={(e) => set({ title: e.target.value })} /></Field>
            <Field label="Priority"><select value={draft.priority} onChange={(e) => set({ priority: e.target.value as Draft["priority"] })}><option value="Normal">{tl("Normal")}</option><option value="Urgent">{tl("Urgent")}</option></select></Field>
            <Field label="Effective from"><input type="date" value={draft.effectiveDate} onChange={(e) => set({ effectiveDate: e.target.value })} /></Field>
            <Field label="Output quantity" required><input inputMode="decimal" value={draft.output} onChange={(e) => set({ output: e.target.value })} /></Field>
          </div>
          <Field label="Reason for the change" required><textarea rows={2} maxLength={2000} value={draft.reason} onChange={(e) => set({ reason: e.target.value })} /></Field>
          <div className="row"><h3>{tl("Proposed components")}</h3><div className="spacer" />
            <Button onClick={() => set({ lines: [...draft.lines, { componentItemId: "", quantity: "1", scrapPercent: "0" }] })}>{tl("+ Add component")}</Button></div>
          <div className="table-wrap"><table className="table">
            <thead><tr><th>{tl("Component")}</th><th className="num">{tl("Qty")}</th><th className="num">{tl("Scrap %")}</th><th /></tr></thead>
            <tbody>{draft.lines.map((l, i) => (
              <tr key={i}>
                <td><select aria-label={tl("Component {n}", { n: i + 1 })} value={l.componentItemId} onChange={(e) => setLine(i, { componentItemId: e.target.value })}>
                  <option value="">{tl("Select…")}</option>
                  {stock.filter((s) => s.id !== bom?.finishedItemId).map((s) => <option key={s.id} value={s.id}>{s.code} · {s.name}</option>)}</select></td>
                <td><input aria-label={tl("Quantity {n}", { n: i + 1 })} inputMode="decimal" value={l.quantity} onChange={(e) => setLine(i, { quantity: e.target.value })} /></td>
                <td><input aria-label={tl("Scrap {n}", { n: i + 1 })} inputMode="decimal" value={l.scrapPercent} onChange={(e) => setLine(i, { scrapPercent: e.target.value })} /></td>
                <td><Button variant="ghost" onClick={() => set({ lines: draft.lines.filter((_, j) => j !== i) })}>{tl("Remove")}</Button></td>
              </tr>))}</tbody>
          </table></div>
        </div>}
      </Modal>
    </>
  );
}

export default function EngineeringChangesPage() {
  return <Suspense fallback={<Loading />}><EngineeringChanges /></Suspense>;
}
