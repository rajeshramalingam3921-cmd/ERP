"use client";
import { useState } from "react";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money, qtyFmt } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { Item, Paged } from "@/lib/types";
import type { PriceList, PriceListKind, ResolvedPrice } from "@/lib/phase10Types";
import { Alert, Badge, Button, Field, Loading, Modal, PageHeader } from "@/components/ui";
import { rich, useT } from "@/lib/i18n";

type RowDraft = { itemId: string; minQuantity: string; rate: string; discountPercent: string };

export default function PriceListsPage() {
  const tl = useT();
  const c = useCompany();
  const { data: lists, loading, error, reload } = useApi<PriceList[]>(`${c.base}/price-lists`);
  const { data: itemsPage } = useApi<Paged<Item>>(`${c.base}/items?pageSize=200`);
  const items = itemsPage?.items ?? [];
  const act = useAction();

  const [editing, setEditing] = useState<PriceList | "new" | null>(null);
  const [code, setCode] = useState("");
  const [name, setName] = useState("");
  const [kind, setKind] = useState<PriceListKind>("Sales");
  const [validFrom, setValidFrom] = useState("");
  const [validTo, setValidTo] = useState("");
  const [isDefault, setIsDefault] = useState(false);
  const [isActive, setIsActive] = useState(true);
  const [notes, setNotes] = useState("");
  const [rows, setRows] = useState<RowDraft[]>([]);

  const [testItem, setTestItem] = useState("");
  const [testQty, setTestQty] = useState("1");
  const [testList, setTestList] = useState("");
  const [resolved, setResolved] = useState<ResolvedPrice | null>(null);

  const canManage = c.has("customers.manage") || c.has("suppliers.manage");

  const openNew = () => {
    setEditing("new"); setCode(""); setName(""); setKind("Sales"); setValidFrom(""); setValidTo("");
    setIsDefault(false); setIsActive(true); setNotes("");
    setRows([{ itemId: items[0]?.id ?? "", minQuantity: "1", rate: "0", discountPercent: "0" }]);
  };

  const openEdit = (pl: PriceList) => {
    setEditing(pl); setCode(pl.code); setName(pl.name); setKind(pl.kind);
    setValidFrom(pl.validFrom ?? ""); setValidTo(pl.validTo ?? "");
    setIsDefault(pl.isDefault); setIsActive(pl.isActive); setNotes(pl.notes ?? "");
    setRows(pl.items.map((x) => ({ itemId: x.itemId, minQuantity: String(x.minQuantity), rate: String(x.rate), discountPercent: String(x.discountPercent) })));
  };

  const save = async () => {
    const body = {
      code, name, kind, validFrom: validFrom || null, validTo: validTo || null, isDefault, isActive, notes: notes || null,
      items: rows.filter((r) => r.itemId).map((r) => ({ itemId: r.itemId, minQuantity: Number(r.minQuantity) || 0, rate: Number(r.rate) || 0, discountPercent: Number(r.discountPercent) || 0 })),
    };
    const path = editing === "new" ? `${c.base}/price-lists` : `${c.base}/price-lists/${(editing as PriceList).id}`;
    const res = await act.run(() => api<PriceList>(path, { method: editing === "new" ? "POST" : "PUT", body: body }), tl("Price list saved."));
    if (res) { setEditing(null); reload(); }
  };

  const resolvePrice = async () => {
    if (!testItem) return;
    const qs = new URLSearchParams({ itemId: testItem, quantity: testQty || "1" });
    if (testList) qs.set("priceListId", testList);
    const res = await act.run(() => api<ResolvedPrice>(`${c.base}/price-lists/resolve?${qs}`));
    if (res) setResolved(res);
  };

  return (
    <div className="stack">
      <PageHeader title="Price lists" subtitle="Tally-style customer, wholesale and quantity-tier price lists"
        actions={canManage && <Button variant="primary" onClick={openNew}>{tl("New price list")}</Button>} />
      {error && <Alert>{error}</Alert>}
      {act.error && <Alert>{act.error}</Alert>}
      {act.notice && <Alert tone="good">{act.notice}</Alert>}

      <div className="card">
        <div className="card-head"><h2>{tl("Price lookup tester")}</h2></div>
        <div className="card-body row wrap gap">
          <Field label="Item">
            <select value={testItem} onChange={(e) => setTestItem(e.target.value)}>
              <option value="">{tl("Select item…")}</option>
              {items.map((i) => <option key={i.id} value={i.id}>{i.code} · {i.name}</option>)}
            </select>
          </Field>
          <Field label="Quantity"><input type="number" step="0.001" value={testQty} onChange={(e) => setTestQty(e.target.value)} style={{ width: 100 }} /></Field>
          <Field label="Price list (optional)">
            <select value={testList} onChange={(e) => setTestList(e.target.value)}>
              <option value="">{tl("Default active list")}</option>
              {(lists ?? []).map((p) => <option key={p.id} value={p.id}>{p.code} · {p.name}</option>)}
            </select>
          </Field>
          <div style={{ alignSelf: "flex-end" }}><Button variant="secondary" onClick={() => void resolvePrice()} busy={act.busy}>{tl("Resolve price")}</Button></div>
          {resolved && (
            <div className="small" style={{ alignSelf: "flex-end", paddingBottom: 8 }}>
              {rich(tl("{rate} · Discount: {discount}% · Source: {source}", { discount: resolved.discountPercent }), {
              rate: <strong>{tl("Rate: {rate}", { rate: money(resolved.rate) })}</strong>, source: <Badge tone="info">{resolved.priceListName ?? resolved.source}</Badge> })}
            </div>
          )}
        </div>
      </div>

      {loading ? <Loading /> : (
        <div className="card">
          <div className="table-wrap"><table className="table">
            <thead><tr><th>{tl("Code")}</th><th>{tl("Name")}</th><th>{tl("Kind")}</th><th>{tl("Validity")}</th><th>{tl("Items")}</th><th>{tl("Status")}</th><th /></tr></thead>
            <tbody>
              {(lists ?? []).length === 0 ? <tr><td colSpan={7} className="muted">{tl("No price lists configured yet.")}</td></tr> : (lists ?? []).map((p) => (
                <tr key={p.id}>
                  <td className="mono">{p.code}</td>
                  <td>{p.name} {p.isDefault && <Badge tone="info">{tl("Default")}</Badge>}</td>
                  <td>{tl(p.kind)}</td>
                  <td className="small">{p.validFrom ? date(p.validFrom) : tl("Any")} → {p.validTo ? date(p.validTo) : tl("Open")}</td>
                  <td className="num">{p.items.length}</td>
                  <td><Badge tone={p.isActive ? "good" : "neutral"}>{p.isActive ? tl("Active") : tl("Inactive")}</Badge></td>
                  <td className="num">{canManage && <Button variant="ghost" onClick={() => openEdit(p)}>{tl("Edit")}</Button>}</td>
                </tr>
              ))}
            </tbody>
          </table></div>
        </div>
      )}

      <Modal title={editing === "new" ? tl("New price list") : tl("Edit price list")} open={editing !== null} onClose={() => setEditing(null)}
        footer={<><Button onClick={() => setEditing(null)}>{tl("Cancel")}</Button><Button variant="primary" busy={act.busy} onClick={() => void save()}>{tl("Save")}</Button></>}>
        <div className="stack">
          <div className="grid grid-2">
            <Field label="Code" required><input value={code} onChange={(e) => setCode(e.target.value)} placeholder={tl("WHOLESALE")} /></Field>
            <Field label="Name" required><input value={name} onChange={(e) => setName(e.target.value)} placeholder={tl("Wholesale Tier 2026")} /></Field>
            <Field label="Kind"><select value={kind} onChange={(e) => setKind(e.target.value as PriceListKind)}><option value="Sales">{tl("Sales")}</option><option value="Purchase">{tl("Purchase")}</option></select></Field>
            <Field label="Valid from"><input type="date" value={validFrom} onChange={(e) => setValidFrom(e.target.value)} /></Field>
            <Field label="Valid to"><input type="date" value={validTo} onChange={(e) => setValidTo(e.target.value)} /></Field>
            <div className="row gap" style={{ alignItems: "flex-end", paddingBottom: 6 }}>
              <label className="row gap-sm"><input type="checkbox" checked={isDefault} onChange={(e) => setIsDefault(e.target.checked)} />{" "}{tl("Default list")}</label>
              <label className="row gap-sm"><input type="checkbox" checked={isActive} onChange={(e) => setIsActive(e.target.checked)} />{" "}{tl("Active")}</label>
            </div>
          </div>
          <Field label="Notes"><input value={notes} onChange={(e) => setNotes(e.target.value)} /></Field>
          <div>
            <div className="row" style={{ marginBottom: 8 }}><h3>{tl("Item price tiers")}</h3><div className="spacer" />
              <Button variant="secondary" onClick={() => setRows([...rows, { itemId: items[0]?.id ?? "", minQuantity: "1", rate: "0", discountPercent: "0" }])}>{tl("+ Add tier")}</Button>
            </div>
            <div className="table-wrap"><table className="table">
              <thead><tr><th>{tl("Item")}</th><th className="num">{tl("Min qty")}</th><th className="num">{tl("Rate (₹)")}</th><th className="num">{tl("Disc %")}</th><th /></tr></thead>
              <tbody>
                {rows.map((r, idx) => (
                  <tr key={idx}>
                    <td>
                      <select value={r.itemId} onChange={(e) => setRows(rows.map((x, i) => i === idx ? { ...x, itemId: e.target.value } : x))}>
                        <option value="">{tl("Select…")}</option>
                        {items.map((it) => <option key={it.id} value={it.id}>{it.code} · {it.name}</option>)}
                      </select>
                    </td>
                    <td><input type="number" step="0.001" value={r.minQuantity} onChange={(e) => setRows(rows.map((x, i) => i === idx ? { ...x, minQuantity: e.target.value } : x))} /></td>
                    <td><input type="number" step="0.01" value={r.rate} onChange={(e) => setRows(rows.map((x, i) => i === idx ? { ...x, rate: e.target.value } : x))} /></td>
                    <td><input type="number" step="0.01" value={r.discountPercent} onChange={(e) => setRows(rows.map((x, i) => i === idx ? { ...x, discountPercent: e.target.value } : x))} /></td>
                    <td><Button variant="ghost" onClick={() => setRows(rows.filter((_, i) => i !== idx))}>✕</Button></td>
                  </tr>
                ))}
              </tbody>
            </table></div>
          </div>
          {editing !== "new" && editing && (
            <p className="small muted">{tl("Currently {count} item tiers configured.", { count: qtyFmt(editing.items.length) })}</p>
          )}
        </div>
      </Modal>
    </div>
  );
}
