"use client";
import Link from "@/components/Link";
import { useParams } from "next/navigation";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { dateTime, qtyFmt } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { BomVersions } from "@/lib/enterpriseP5Types";
import { Alert, Badge, Button, Loading, PageHeader } from "@/components/ui";
import { useT } from "@/lib/i18n";

export default function BomVersionsPage() {
  const tl = useT();
  const { id } = useParams<{ id: string }>();
  const c = useCompany();
  const url = `${c.base}/engineering-changes/boms/${id}/versions`;
  const { data, error, loading, setData } = useApi<BomVersions>(url);
  const act = useAction();
  const toggle = (enabled: boolean) => act.run(async () => {
    setData(await api<BomVersions>(`${c.base}/engineering-changes/boms/${id}/change-control`, { method: "PUT", body: { enabled } }));
  }, enabled ? tl("Change control is on: components now change only through approved engineering changes.") : tl("Change control is off."));
  if (loading && !data) return <Loading />;
  if (!data) return <Alert>{error}</Alert>;
  return (
    <>
      <PageHeader title={tl("{bomCode} versions", { bomCode: data.bomCode })} subtitle={tl("Current revision {revision}. Every change to components or output quantity keeps the earlier version.", { revision: data.revision })}
        actions={<div className="row gap-sm">
          <Link className="btn btn-ghost" href={`${c.path}/boms`}>{tl("All BOMs")}</Link>
          {c.has("plm.manage") && <Link className="btn btn-primary" href={`${c.path}/engineering-changes?bom=${id}`}>{tl("Raise change")}</Link>}
          {(data.changeControlled ? c.has("plm.approve") : c.has("plm.manage")) &&
            <Button busy={act.busy} onClick={() => void toggle(!data.changeControlled)}>{data.changeControlled ? tl("Turn off change control") : tl("Put under change control")}</Button>}
        </div>} />
      <Alert>{act.error}</Alert>
      <Alert kind="success">{act.notice}</Alert>
      <p>{data.changeControlled ? <Badge tone="info">{tl("Under change control")}</Badge> : <Badge>{tl("Direct edits allowed")}</Badge>}</p>
      {data.versions.map((v) => (
        <div className="card" key={v.revision}>
          <h3>{tl("Revision {revision}", { revision: v.revision })}{" "}{v.current ? <Badge tone="good">{tl("Current")}</Badge> : <Badge>{tl("Superseded")}</Badge>}</h3>
          <p className="small muted">{tl("Output {outputQuantity}", { outputQuantity: qtyFmt(v.outputQuantity) })}
            {!v.current && <>{" "}· {tl("replaced {supersededAt} by", { supersededAt: v.supersededAt ? dateTime(v.supersededAt) : "" })}{" "}{v.engineeringChangeId
              ? <Link href={`${c.path}/engineering-changes/${v.engineeringChangeId}`}>{v.supersededBy}</Link> : v.supersededBy}</>}</p>
          <div className="table-wrap"><table className="table">
            <thead><tr><th>#</th><th>{tl("Component")}</th><th className="num">{tl("Qty")}</th><th className="num">{tl("Scrap %")}</th></tr></thead>
            <tbody>{v.lines.map((l) => <tr key={l.lineNo}><td>{l.lineNo}</td><td><strong>{l.componentCode}</strong> · {l.componentName}</td>
              <td className="num">{qtyFmt(l.quantity)}</td><td className="num">{l.scrapPercent}</td></tr>)}</tbody>
          </table></div>
        </div>
      ))}
    </>
  );
}
