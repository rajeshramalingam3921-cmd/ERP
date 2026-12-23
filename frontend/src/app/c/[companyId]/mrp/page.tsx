"use client";
import { useCompany } from "@/lib/company";
import { qtyFmt } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { MrpReport } from "@/lib/phase10Types";
import { ExportButtons } from "@/components/ExportButtons";
import { Alert, Badge, Loading, PageHeader } from "@/components/ui";
import { useT } from "@/lib/i18n";

export default function MrpPage() {
  const tl = useT();
  const c = useCompany();
  const path = `${c.base}/manufacturing/mrp`;
  const { data, loading, error } = useApi<MrpReport>(path);

  return (
    <div className="stack">
      <PageHeader title="Material requirements planning (MRP)" subtitle="Multi-level net requirements: open sales orders, reorder levels and released production orders, exploded level by level through active BOMs"
        actions={<ExportButtons path={path} name="mrp_plan" />} />
      {error && <Alert>{error}</Alert>}
      {loading ? <Loading /> : data && (
        <div className="stack">
          <div className="grid grid-3">
            <div className="stat card"><div className="stat-label">{tl("Items with net shortage")}</div><div className={`stat-value ${data.shortageCount > 0 ? "text-bad" : ""}`}>{data.shortageCount}</div></div>
            <div className="stat card"><div className="stat-label">{tl("Total planned items")}</div><div className="stat-value">{data.rows.length}</div></div>
            <div className="stat card"><div className="stat-label">{tl("BOM levels")}</div><div className="stat-value" data-testid="mrp-levels">{data.levels}</div></div>
          </div>
          {data.levelsCapped && <Alert kind="warning">{tl("The BOM structure is deeper than the planning limit (or loops); requirements below the limit are not exploded. Check the BOMs.")}</Alert>}
          <div className="card"><div className="table-wrap"><table className="table">
            <thead><tr><th>{tl("Item")}</th><th className="num">{tl("Level")}</th><th>{tl("BOM")}</th><th className="num">{tl("Sales demand")}</th><th className="num">{tl("BOM demand")}</th><th className="num">{tl("For released orders")}</th><th className="num">{tl("Reorder")}</th><th className="num">{tl("Gross req.")}</th><th className="num">{tl("On hand")}</th><th className="num">{tl("On PO/MO")}</th><th className="num">{tl("Shortage")}</th><th>{tl("Action")}</th></tr></thead>
            <tbody>
              {data.rows.length === 0 ? <tr><td colSpan={12} className="muted">{tl("No active stock requirements.")}</td></tr> : data.rows.map((r) => (
                <tr key={r.itemId} data-testid={`mrp-${r.itemCode}`}>
                  <td><strong>{r.itemCode}</strong> · {r.itemName}{(r.drivenBy ?? []).length > 0 && <div className="muted small">{tl("For {drivenBy}", { drivenBy: (r.drivenBy ?? []).join(", ") })}</div>}</td>
                  <td className="num">{r.level}</td>
                  <td className="mono">{r.bomCode ?? "—"}</td>
                  <td className="num">{qtyFmt(r.salesDemand)}</td>
                  <td className="num">{qtyFmt(r.bomComponentDemand)}</td>
                  <td className="num">{qtyFmt(r.productionComponentDemand)}</td>
                  <td className="num">{qtyFmt(r.reorderTarget)}</td>
                  <td className="num"><strong>{qtyFmt(r.grossRequirement)}</strong> {r.uom}</td>
                  <td className="num">{qtyFmt(r.onHand)}</td>
                  <td className="num">{qtyFmt(r.onOrderPurchase + r.onOrderProduction)}</td>
                  <td className={`num ${r.netShortage > 0 ? "text-bad" : ""}`}><strong>{qtyFmt(r.netShortage)}</strong></td>
                  <td><Badge tone={r.suggestedAction === "Sufficient" ? "good" : r.suggestedAction === "Manufacture" ? "info" : "warn"}>{r.suggestedAction}</Badge></td>
                </tr>
              ))}
            </tbody>
          </table></div></div>
        </div>
      )}
    </div>
  );
}
