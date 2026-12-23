"use client";
import Link from "@/components/Link";
import { useState } from "react";
import { useCompany } from "@/lib/company";
import { date, money, qtyFmt } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { Paged } from "@/lib/types";
import type { ProductionOrder } from "@/lib/phase10Types";
import { Alert, Badge, Button, Loading, PageHeader } from "@/components/ui";

const TONE: Record<string, "neutral" | "info" | "warn" | "good" | "bad"> = {
  Draft: "neutral", Released: "info", InProgress: "warn", Completed: "good", Cancelled: "bad",
};

export default function ProductionOrdersPage() {
  const c = useCompany();
  const [status, setStatus] = useState("");
  const { data, loading, error } = useApi<Paged<ProductionOrder>>(`${c.base}/manufacturing/orders${status ? `?status=${status}` : ""}`);

  return (
    <div className="stack">
      <PageHeader title="Production orders" subtitle="Issue raw materials to WIP (1148) and receive finished goods into stock"
        actions={c.has("inventory.adjust") && <Link href={`${c.path}/production-orders/new`}><Button variant="primary">New production order</Button></Link>} />
      <div className="row gap-sm">
        {["", "Draft", "Released", "InProgress", "Completed", "Cancelled"].map((s) => (
          <Button key={s || "all"} variant={status === s ? "primary" : "secondary"} onClick={() => setStatus(s)}>{s || "All"}</Button>
        ))}
      </div>
      {error && <Alert>{error}</Alert>}
      {loading ? <Loading /> : (
        <div className="card"><div className="table-wrap"><table className="table">
          <thead><tr><th>Order #</th><th>Date</th><th>Finished item</th><th>BOM</th><th>Warehouses</th><th className="num">Planned</th><th className="num">Completed</th><th className="num">Total cost</th><th>Status</th></tr></thead>
          <tbody>
            {(data?.items ?? []).length === 0 ? <tr><td colSpan={9} className="muted">No production orders found.</td></tr> : data!.items.map((o) => (
              <tr key={o.id}>
                <td className="mono"><Link href={`${c.path}/production-orders/${o.id}`}>{o.number ?? "(Draft)"}</Link></td>
                <td>{date(o.orderDate)}</td>
                <td><strong>{o.finishedCode}</strong> · {o.finishedName}</td>
                <td className="mono">{o.bomCode}</td>
                <td className="small mono">{o.sourceWarehouseCode} → {o.targetWarehouseCode}</td>
                <td className="num">{qtyFmt(o.plannedQuantity)}</td>
                <td className="num">{qtyFmt(o.completedQuantity)}</td>
                <td className="num">{money(o.totalProductionCost)}</td>
                <td><Badge tone={TONE[o.status] ?? "neutral"}>{o.status}</Badge>{o.onHold && <> <Badge tone="warn">On hold</Badge></>}</td>
              </tr>
            ))}
          </tbody>
        </table></div></div>
      )}
    </div>
  );
}
