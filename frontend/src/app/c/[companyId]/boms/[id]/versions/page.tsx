"use client";
import Link from "@/components/Link";
import { useParams } from "next/navigation";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { dateTime, qtyFmt } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { BomVersions } from "@/lib/enterpriseP5Types";
import { Alert, Badge, Button, Loading, PageHeader } from "@/components/ui";

export default function BomVersionsPage() {
  const { id } = useParams<{ id: string }>();
  const c = useCompany();
  const url = `${c.base}/engineering-changes/boms/${id}/versions`;
  const { data, error, loading, setData } = useApi<BomVersions>(url);
  const act = useAction();
  const toggle = (enabled: boolean) => act.run(async () => {
    setData(await api<BomVersions>(`${c.base}/engineering-changes/boms/${id}/change-control`, { method: "PUT", body: { enabled } }));
  }, enabled ? "Change control is on: components now change only through approved engineering changes." : "Change control is off.");
  if (loading && !data) return <Loading />;
  if (!data) return <Alert>{error}</Alert>;
  return (
    <>
      <PageHeader title={`${data.bomCode} versions`} subtitle={`Current revision ${data.revision}. Every change to components or output quantity keeps the earlier version.`}
        actions={<div className="row gap-sm">
          <Link className="btn btn-ghost" href={`${c.path}/boms`}>All BOMs</Link>
          {c.has("plm.manage") && <Link className="btn btn-primary" href={`${c.path}/engineering-changes?bom=${id}`}>Raise change</Link>}
          {(data.changeControlled ? c.has("plm.approve") : c.has("plm.manage")) &&
            <Button busy={act.busy} onClick={() => void toggle(!data.changeControlled)}>{data.changeControlled ? "Turn off change control" : "Put under change control"}</Button>}
        </div>} />
      <Alert>{act.error}</Alert>
      <Alert kind="success">{act.notice}</Alert>
      <p>{data.changeControlled ? <Badge tone="info">Under change control</Badge> : <Badge>Direct edits allowed</Badge>}</p>
      {data.versions.map((v) => (
        <div className="card" key={v.revision}>
          <h3>Revision {v.revision} {v.current ? <Badge tone="good">Current</Badge> : <Badge>Superseded</Badge>}</h3>
          <p className="small muted">Output {qtyFmt(v.outputQuantity)}
            {!v.current && <> · replaced {v.supersededAt ? dateTime(v.supersededAt) : ""} by {v.engineeringChangeId
              ? <Link href={`${c.path}/engineering-changes/${v.engineeringChangeId}`}>{v.supersededBy}</Link> : v.supersededBy}</>}</p>
          <div className="table-wrap"><table className="table">
            <thead><tr><th>#</th><th>Component</th><th className="num">Qty</th><th className="num">Scrap %</th></tr></thead>
            <tbody>{v.lines.map((l) => <tr key={l.lineNo}><td>{l.lineNo}</td><td><strong>{l.componentCode}</strong> · {l.componentName}</td>
              <td className="num">{qtyFmt(l.quantity)}</td><td className="num">{l.scrapPercent}</td></tr>)}</tbody>
          </table></div>
        </div>
      ))}
    </>
  );
}
