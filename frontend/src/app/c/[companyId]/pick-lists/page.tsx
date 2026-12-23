"use client";
import Link from "@/components/Link";
import { useState } from "react";
import { useCompany } from "@/lib/company";
import { dateTime, qtyFmt } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { PickList } from "@/lib/types";
import { Alert, Field, Loading, PageHeader, StatusBadge } from "@/components/ui";
import { useT } from "@/lib/i18n";

/** The store's picking queue: open pick lists oldest first, each linking to its delivery challan where picking is recorded. */
export default function PickListsPage() {
  const tl = useT();
  const c = useCompany();
  const [status, setStatus] = useState("Open");
  const { data, error, loading } = useApi<PickList[]>(`${c.base}/pick-lists?status=${status}`);
  return (
    <>
      <PageHeader title="Pick lists" subtitle="What the store has to pick for draft delivery challans, by bin." />
      <div className="card"><div className="card-body form-grid">
        <Field label="Status"><select value={status} onChange={(e) => setStatus(e.target.value)}>
          <option value="Open">{tl("Open")}</option><option value="Picked">{tl("Picked")}</option><option value="Cancelled">{tl("Cancelled")}</option></select></Field>
      </div></div>
      <Alert>{error}</Alert>
      {loading && !data ? <Loading /> : (
        <div className="card"><div className="table-wrap"><table data-testid="pick-lists">
          <thead><tr><th>{tl("Pick list")}</th><th>{tl("Created")}</th><th>{tl("Warehouse")}</th><th>{tl("Lines to pick")}</th><th>{tl("Status")}</th><th></th></tr></thead>
          <tbody>{(data ?? []).length === 0 ? <tr><td colSpan={6} className="muted">{tl("Nothing here.")}</td></tr> : (data ?? []).map((p) => (
            <tr key={p.id}>
              <td className="mono">{p.number}</td><td className="small">{dateTime(p.createdAt)}</td><td className="mono">{p.warehouseCode}</td>
              <td>{p.lines.map((l) => <div key={l.id} className="small">{l.binCode ? <span className="mono">[{l.binCode}] </span> : null}{l.itemCode} × {qtyFmt(l.requiredQuantity)} {l.uom}</div>)}</td>
              <td><StatusBadge status={p.status} /></td>
              <td><Link href={`${c.path}/deliveries/${p.deliveryId}`}>{tl("Open challan")}</Link></td>
            </tr>))}</tbody>
        </table></div></div>
      )}
    </>
  );
}
