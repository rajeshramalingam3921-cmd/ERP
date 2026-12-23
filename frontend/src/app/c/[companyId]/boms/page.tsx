"use client";
import Link from "@/components/Link";
import { useState } from "react";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { money, qtyFmt } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { Item, Paged } from "@/lib/types";
import type { Bom } from "@/lib/phase10Types";
import { Alert, Badge, Button, Field, Loading, Modal, PageHeader } from "@/components/ui";
import { RoutingModal } from "@/components/ShopFloor";
import { useT } from "@/lib/i18n";

type LineDraft = { componentItemId: string; quantity: string; scrapPercent: string; notes: string };

export default function BomsPage() {
  const tl = useT();
  const c = useCompany();
  const [routingFor, setRoutingFor] = useState<Bom | null>(null);
  const { data: boms, loading, error, reload } = useApi<Bom[]>(`${c.base}/manufacturing/boms`);
  const { data: itemsPage } = useApi<Paged<Item>>(`${c.base}/items?type=Stock&pageSize=200`);
  const stockItems = itemsPage?.items ?? [];
  const act = useAction();

  const [editing, setEditing] = useState<Bom | "new" | null>(null);
  const [code, setCode] = useState("");
  const [name, setName] = useState("");
  const [finishedItemId, setFinishedItemId] = useState("");
  const [outputQuantity, setOutputQuantity] = useState("1");
  const [standardOverhead, setStandardOverhead] = useState("0");
  const [isActive, setIsActive] = useState(true);
  const [notes, setNotes] = useState("");
  const [lines, setLines] = useState<LineDraft[]>([]);

  const canManage = c.has("items.manage");

  const openNew = () => {
    setEditing("new"); setCode(""); setName(""); setFinishedItemId(stockItems[0]?.id ?? "");
    setOutputQuantity("1"); setStandardOverhead("0"); setIsActive(true); setNotes("");
    setLines([{ componentItemId: stockItems[1]?.id ?? stockItems[0]?.id ?? "", quantity: "1", scrapPercent: "0", notes: "" }]);
  };

  const openEdit = (b: Bom) => {
    setEditing(b); setCode(b.code); setName(b.name); setFinishedItemId(b.finishedItemId);
    setOutputQuantity(String(b.outputQuantity)); setStandardOverhead(String(b.standardOverhead));
    setIsActive(b.isActive); setNotes(b.notes ?? "");
    setLines(b.lines.map((l) => ({ componentItemId: l.componentItemId, quantity: String(l.quantity), scrapPercent: String(l.scrapPercent), notes: l.notes ?? "" })));
  };

  const save = async () => {
    const body = {
      code, name, finishedItemId, outputQuantity: Number(outputQuantity) || 1, standardOverhead: Number(standardOverhead) || 0,
      isActive, notes: notes || null,
      lines: lines.filter((l) => l.componentItemId).map((l) => ({
        componentItemId: l.componentItemId, quantity: Number(l.quantity) || 0, scrapPercent: Number(l.scrapPercent) || 0, notes: l.notes || null,
      })),
    };
    const path = editing === "new" ? `${c.base}/manufacturing/boms` : `${c.base}/manufacturing/boms/${(editing as Bom).id}`;
    const res = await act.run(() => api<Bom>(path, { method: editing === "new" ? "POST" : "PUT", body: body }), tl("BOM saved."));
    if (res) { setEditing(null); reload(); }
  };

  return (
    <div className="stack">
      {routingFor && <RoutingModal bomId={routingFor.id} bomCode={routingFor.code} onClose={() => setRoutingFor(null)} />}
      <PageHeader title="Bills of materials (BOM)" subtitle="Product recipes mapping finished goods to raw materials and scrap %"
        actions={canManage && <Button variant="primary" onClick={openNew}>{tl("New BOM")}</Button>} />
      {error && <Alert>{error}</Alert>}
      {act.error && <Alert>{act.error}</Alert>}
      {act.notice && <Alert tone="good">{act.notice}</Alert>}

      {loading ? <Loading /> : (
        <div className="card"><div className="table-wrap"><table className="table">
          <thead><tr><th>{tl("BOM Code")}</th><th>{tl("Name")}</th><th>{tl("Finished item")}</th><th className="num">{tl("Output qty")}</th><th className="num">{tl("Std overhead")}</th><th>{tl("Components")}</th><th>{tl("Status")}</th><th /></tr></thead>
          <tbody>
            {(boms ?? []).length === 0 ? <tr><td colSpan={8} className="muted">{tl("No BOMs created yet.")}</td></tr> : (boms ?? []).map((b) => (
              <tr key={b.id}>
                <td className="mono">{b.code} <span className="small muted">{tl("rev {revision}", { revision: b.revision })}</span>{b.changeControlled && <> <Badge tone="info">{tl("Change control")}</Badge></>}</td>
                <td>{b.name}</td>
                <td><strong>{b.finishedCode}</strong> · {b.finishedName}</td>
                <td className="num">{qtyFmt(b.outputQuantity)} {b.uom}</td>
                <td className="num">{money(b.standardOverhead)}</td>
                <td className="small">{b.lines.map((l) => `${l.componentCode} × ${qtyFmt(l.grossQuantity)} ${l.uom}`).join(", ")}</td>
                <td><Badge tone={b.isActive ? "good" : "neutral"}>{b.isActive ? tl("Active") : tl("Inactive")}</Badge></td>
                <td className="num"><Button variant="ghost" onClick={() => setRoutingFor(b)}>{tl("Routing")}</Button><Link className="btn btn-ghost" href={`${c.path}/boms/${b.id}/versions`}>{tl("Versions")}</Link>{canManage && !b.changeControlled && <Button variant="ghost" onClick={() => openEdit(b)}>{tl("Edit")}</Button>}</td>
              </tr>
            ))}
          </tbody>
        </table></div></div>
      )}

      <Modal title={editing === "new" ? tl("New Bill of Materials") : tl("Edit Bill of Materials")} open={editing !== null} onClose={() => setEditing(null)}
        footer={<><Button onClick={() => setEditing(null)}>{tl("Cancel")}</Button><Button variant="primary" busy={act.busy} onClick={() => void save()}>{tl("Save BOM")}</Button></>}>
        <div className="stack">
          <div className="grid grid-2">
            <Field label="BOM Code" required><input value={code} onChange={(e) => setCode(e.target.value)} placeholder={tl("BOM-001")} /></Field>
            <Field label="Name" required><input value={name} onChange={(e) => setName(e.target.value)} placeholder={tl("Motor Assembly Standard")} /></Field>
            <Field label="Finished stock item" required>
              <select value={finishedItemId} onChange={(e) => setFinishedItemId(e.target.value)}>
                <option value="">{tl("Select finished item…")}</option>
                {stockItems.map((i) => <option key={i.id} value={i.id}>{i.code} · {i.name}</option>)}
              </select>
            </Field>
            <Field label="Output quantity"><input type="number" step="0.001" value={outputQuantity} onChange={(e) => setOutputQuantity(e.target.value)} /></Field>
            <Field label="Standard overhead (₹)"><input type="number" step="0.01" value={standardOverhead} onChange={(e) => setStandardOverhead(e.target.value)} /></Field>
            <div style={{ alignSelf: "flex-end", paddingBottom: 8 }}>
              <label className="row gap-sm"><input type="checkbox" checked={isActive} onChange={(e) => setIsActive(e.target.checked)} />{" "}{tl("Active")}</label>
            </div>
          </div>
          <Field label="Notes"><input value={notes} onChange={(e) => setNotes(e.target.value)} /></Field>
          <div>
            <div className="row" style={{ marginBottom: 8 }}><h3>{tl("Raw-material components")}</h3><div className="spacer" />
              <Button variant="secondary" onClick={() => setLines([...lines, { componentItemId: "", quantity: "1", scrapPercent: "0", notes: "" }])}>{tl("+ Add component")}</Button>
            </div>
            <div className="table-wrap"><table className="table">
              <thead><tr><th>{tl("Component")}</th><th className="num">{tl("Qty")}</th><th className="num">{tl("Scrap %")}</th><th /></tr></thead>
              <tbody>
                {lines.map((l, idx) => (
                  <tr key={idx}>
                    <td>
                      <select value={l.componentItemId} onChange={(e) => setLines(lines.map((x, i) => i === idx ? { ...x, componentItemId: e.target.value } : x))}>
                        <option value="">{tl("Select component…")}</option>
                        {stockItems.filter((i) => i.id !== finishedItemId).map((i) => <option key={i.id} value={i.id}>{i.code} · {i.name}</option>)}
                      </select>
                    </td>
                    <td><input type="number" step="0.001" value={l.quantity} onChange={(e) => setLines(lines.map((x, i) => i === idx ? { ...x, quantity: e.target.value } : x))} /></td>
                    <td><input type="number" step="0.01" value={l.scrapPercent} onChange={(e) => setLines(lines.map((x, i) => i === idx ? { ...x, scrapPercent: e.target.value } : x))} /></td>
                    <td><Button variant="ghost" onClick={() => setLines(lines.filter((_, i) => i !== idx))}>✕</Button></td>
                  </tr>
                ))}
              </tbody>
            </table></div>
          </div>
        </div>
      </Modal>
    </div>
  );
}
