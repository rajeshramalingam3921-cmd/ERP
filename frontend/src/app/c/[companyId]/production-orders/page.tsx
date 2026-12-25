"use client";
import Link from "@/components/Link";
import { useState } from "react";
import { useCompany } from "@/lib/company";
import { date, money, qtyFmt, words } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { Paged } from "@/lib/types";
import type { ProductionOrder } from "@/lib/phase10Types";
import { Alert, Badge, Button, Loading, PageHeader } from "@/components/ui";
import { useT } from "@/lib/i18n";

const TONE: Record<string, "neutral" | "info" | "warn" | "good" | "bad"> = {
  Draft: "neutral", PendingApproval: "warn", Released: "info", InProgress: "warn", Completed: "good", Cancelled: "bad",
};

export default function ProductionOrdersPage() {
  const tl = useT();
  const c = useCompany();
  const [status, setStatus] = useState("");
  const { data, loading, error } = useApi<Paged<ProductionOrder>>(`${c.base}/manufacturing/orders${status ? `?status=${status}` : ""}`);

  return (
    <div className="stack">
      <PageHeader title="Production orders" subtitle="Issue raw materials to WIP (1148) and receive finished goods into stock"
        actions={c.has("inventory.adjust") && <Link href={`${c.path}/production-orders/new`}><Button variant="primary">{tl("New production order")}</Button></Link>} />
      <div className="row gap-sm">
        {["", "Draft", "PendingApproval", "Released", "InProgress", "Completed", "Cancelled"].map((s) => (
          <Button key={s || "all"} variant={status === s ? "primary" : "secondary"} onClick={() => setStatus(s)}>{s ? tl(words(s)) : tl("All")}</Button>
        ))}
      </div>
      {error && <Alert>{error}</Alert>}
      {loading ? <Loading /> : (
        <div className="card"><div className="table-wrap"><table className="table">
          <thead><tr><th>{tl("Order #")}</th><th>{tl("Date")}</th><th>{tl("Finished item")}</th><th>{tl("BOM")}</th><th>{tl("Warehouses")}</th><th className="num">{tl("Planned")}</th><th className="num">{tl("Completed")}</th><th className="num">{tl("Total cost")}</th><th>{tl("Status")}</th></tr></thead>
          <tbody>
            {(data?.items ?? []).length === 0 ? <tr><td colSpan={9} className="muted">{tl("No production orders found.")}</td></tr> : data!.items.map((o) => (
              <tr key={o.id}>
                <td className="mono"><Link href={`${c.path}/production-orders/${o.id}`}>{o.number ?? tl("(Draft)")}</Link></td>
                <td>{date(o.orderDate)}</td>
                <td><strong>{o.finishedCode}</strong> · {o.finishedName}</td>
                <td className="mono">{o.bomCode}</td>
                <td className="small mono">{o.sourceWarehouseCode} → {o.targetWarehouseCode}</td>
                <td className="num">{qtyFmt(o.plannedQuantity)}</td>
                <td className="num">{qtyFmt(o.completedQuantity)}</td>
                <td className="num">{money(o.totalProductionCost)}</td>
                <td><Badge tone={TONE[o.status] ?? "neutral"}>{tl(words(o.status))}</Badge>{o.onHold && <> <Badge tone="warn">{tl("On hold")}</Badge></>}</td>
              </tr>
            ))}
          </tbody>
        </table></div></div>
      )}
    </div>
  );
}
