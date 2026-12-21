"use client";
import { useMemo, useState } from "react";
import { useCompany } from "@/lib/company";
import { dateTime } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import { Alert, Badge, Button, Empty, Loading, PageHeader } from "@/components/ui";

type Issue = { area: string; id: string; code: string; name: string; problem: string; rule: string };
type Report = { checkedAt: string; customers: number; suppliers: number; items: number; issueCount: number; byRule: Record<string, number>; issues: Issue[] };
const RULE_LABEL: Record<string, string> = {
  state_missing: "State code missing", gstin_format: "GSTIN format", gstin_state: "GSTIN state differs", gstin_pan: "GSTIN / PAN differ",
  contact_missing: "No contact details", duplicate_gstin: "Duplicate GSTIN", duplicate_pan: "Duplicate PAN", duplicate_name: "Duplicate name",
  hsn_missing: "HSN missing", hsn_format: "HSN format",
};
const ruleLabel = (r: string) => { const [area, rule] = r.split("."); return `${area[0].toUpperCase()}${area.slice(1)}: ${RULE_LABEL[rule] ?? rule}`; };
const LINK: Record<string, string> = { Customer: "customers", Supplier: "suppliers", Item: "items" };

export default function DataQualityPage() {
  const c = useCompany();
  const { data, error, loading, reload } = useApi<Report>(`${c.base}/admin/data-quality`);
  const [rule, setRule] = useState("");
  const rows = useMemo(() => (data?.issues ?? []).filter((i) => !rule || i.rule === rule), [data, rule]);
  return (
    <>
      <PageHeader title="Master data quality" subtitle="Active customers, suppliers and items checked for GST and duplicate problems. This check changes nothing."
        actions={<Button busy={loading} onClick={() => void reload()}>Check again</Button>} />
      <Alert>{error}</Alert>
      {loading && !data ? <Loading /> : data && <>
        <div className="grid grid-4">
          <div className="card stat"><div className="stat-label">Problems found</div><div className="stat-value">{data.issueCount}</div></div>
          <div className="card stat"><div className="stat-label">Customers checked</div><div className="stat-value">{data.customers}</div></div>
          <div className="card stat"><div className="stat-label">Suppliers checked</div><div className="stat-value">{data.suppliers}</div></div>
          <div className="card stat"><div className="stat-label">Items checked</div><div className="stat-value">{data.items}</div></div>
        </div>
        <div className="filters">
          <label>Problem <select value={rule} onChange={(e) => setRule(e.target.value)}>
            <option value="">All ({data.issueCount})</option>
            {Object.entries(data.byRule).map(([k, n]) => <option key={k} value={k}>{ruleLabel(k)} ({n})</option>)}
          </select></label>
          <span className="small muted">Checked {dateTime(data.checkedAt)}</span>
        </div>
        {data.issueCount > data.issues.length && <Alert kind="warning">Showing the first {data.issues.length} of {data.issueCount} problems.</Alert>}
        {rows.length === 0 ? <Empty title="No problems found">Every active record passed these checks.</Empty> : (
          <div className="table-wrap"><table>
            <thead><tr><th>Record</th><th>Code</th><th>Name</th><th>Problem</th><th>Check</th></tr></thead>
            <tbody>{rows.map((i, n) => (
              <tr key={`${i.id}-${i.rule}-${n}`}>
                <td>{i.area}</td>
                <td>{LINK[i.area] && c.has(i.area === "Item" ? "inventory.view" : i.area === "Customer" ? "customers.view" : "suppliers.view")
                  ? <a href={`${c.path}/${LINK[i.area]}`}>{i.code}</a> : i.code}</td>
                <td>{i.name}</td><td>{i.problem}</td><td><Badge tone="warn">{ruleLabel(i.rule)}</Badge></td>
              </tr>))}
            </tbody>
          </table></div>
        )}
      </>}
    </>
  );
}
