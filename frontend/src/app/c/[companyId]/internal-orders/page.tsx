"use client";
import Link from "next/link";
import { useRouter } from "next/navigation";
import { useState } from "react";
import { useCompany } from "@/lib/company";
import { date, money } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import { ORDER_STATUS, type InternalOrder } from "@/lib/enterpriseP3Types";
import { Alert, Badge, Button, Empty, Field, Loading, PageHeader } from "@/components/ui";
import { InternalOrderForm } from "@/components/InternalOrderForm";

export default function InternalOrdersPage() {
  const c = useCompany();
  const router = useRouter();
  const [status, setStatus] = useState("");
  const [creating, setCreating] = useState(false);
  const { data, error, loading } = useApi<InternalOrder[]>(`${c.base}/internal-orders${status ? `?status=${status}` : ""}`);
  return (
    <>
      <PageHeader title="Internal orders" subtitle="Collect the costs of an event, campaign or one-off job against a budget. Journals post to released orders."
        actions={c.has("accounts.manage") && !creating && <Button variant="primary" onClick={() => setCreating(true)}>New internal order</Button>} />
      {creating && <InternalOrderForm onCancel={() => setCreating(false)} onSaved={(o) => router.push(`${c.path}/internal-orders/${o.id}`)} />}
      <div className="filters"><Field label="Status"><select aria-label="Status" value={status} onChange={(e) => setStatus(e.target.value)}><option value="">All</option>
        {Object.entries(ORDER_STATUS).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}</select></Field></div>
      <Alert>{error}</Alert>
      <div className="card">
        {loading && !data ? <Loading /> : !data?.length ? <Empty title="No internal orders found." /> : <div className="table-wrap"><table>
          <thead><tr><th>Code</th><th>Name</th><th>Type</th><th>Period</th><th>Status</th><th className="num">Budget</th><th className="num">Actual (net)</th><th className="num">Remaining</th><th className="num">Used</th></tr></thead>
          <tbody>{data.map((o) => (
            <tr key={o.id} className="clickable" onClick={() => router.push(`${c.path}/internal-orders/${o.id}`)}>
              <td className="mono"><Link href={`${c.path}/internal-orders/${o.id}`} onClick={(e) => e.stopPropagation()}>{o.code}</Link></td><td>{o.name}</td><td>{o.orderType}</td>
              <td>{o.startDate ? date(o.startDate) : "—"} – {o.endDate ? date(o.endDate) : "—"}</td>
              <td><Badge tone={ORDER_STATUS[o.status].tone}>{ORDER_STATUS[o.status].label}</Badge></td>
              <td className="num">{money(o.budget)}</td><td className="num">{money(o.netCost)}</td>
              <td className="num">{o.remaining < 0 ? <Badge tone="bad">{money(o.remaining)}</Badge> : money(o.remaining)}</td>
              <td className="num">{o.utilisationPercent === null ? "—" : `${o.utilisationPercent.toFixed(1)}%`}</td>
            </tr>
          ))}</tbody>
        </table></div>}
      </div>
    </>
  );
}
