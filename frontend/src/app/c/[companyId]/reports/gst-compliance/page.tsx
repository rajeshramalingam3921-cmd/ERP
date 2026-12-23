"use client";
import { useState } from "react";
import Link from "@/components/Link";
import { api, download } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { Gstr2bReconcileReport, Gstr3bReport } from "@/lib/phase10Types";
import { ExportButtons } from "@/components/ExportButtons";
import { Alert, Badge, Button, Field, Loading, PageHeader } from "@/components/ui";
import { useT } from "@/lib/i18n";

function monthStart() {
  const d = new Date();
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, "0")}-01`;
}

export default function GstCompliancePage() {
  const tl = useT();
  const c = useCompany();
  const [tab, setTab] = useState<"3b" | "2b">("3b");
  const [from, setFrom] = useState(monthStart);
  const [to, setTo] = useState(todayIso);
  const [branchId, setBranchId] = useState("");
  const act = useAction();

  const qs = `from=${from}&to=${to}${branchId ? `&branchId=${branchId}` : ""}`;
  const gstr3bPath = `${c.base}/reports/tax/gstr3b?${qs}`;
  const { data: gstr3b, loading, error } = useApi<Gstr3bReport>(gstr3bPath);

  const [csv2b, setCsv2b] = useState("supplier_gstin,invoice_number,invoice_date,taxable_value,cgst,sgst,igst\n");
  const [tol, setTol] = useState("1.00");
  const [recon, setRecon] = useState<Gstr2bReconcileReport | null>(null);

  const run2b = async () => {
    const res = await act.run(() => api<Gstr2bReconcileReport>(`${c.base}/reports/tax/gstr2b-reconcile`, {
      method: "POST",
      body: { from, to, csvContent: csv2b, tolerance: Number(tol) || 1 },
    }), tl("GSTR-2B reconciliation completed."));
    if (res) setRecon(res);
  };

  return (
    <div className="stack">
      <PageHeader title="GST Returns & 2B Reconciliation" subtitle="GSTR-1 JSON, GSTR-3B (with RCM & TCS), and GSTR-2B supplier ITC matching"
        actions={
          <div className="row wrap gap-sm">
            <Button variant="primary" onClick={() => void download(`${c.base}/reports/tax/gstr1-json?${qs}&download=true`, `GSTR1_${from}.json`)}>{tl("Download GSTR-1 JSON")}</Button>
            <Button variant="secondary" onClick={() => void download(`${gstr3bPath}&format=json`, `GSTR3B_${from}.json`)}>{tl("Download GSTR-3B JSON")}</Button>
            <ExportButtons path={gstr3bPath} name={`gstr3b_${from}_${to}`} />
          </div>
        } />

      <div className="card"><div className="card-body row wrap gap">
        <Field label="From"><input type="date" value={from} onChange={(e) => setFrom(e.target.value)} /></Field>
        <Field label="To"><input type="date" value={to} onChange={(e) => setTo(e.target.value)} /></Field>
        <Field label="Branch">
          <select value={branchId} onChange={(e) => setBranchId(e.target.value)}>
            <option value="">{tl("All branches")}</option>
            {c.branches.map((b) => <option key={b.id} value={b.id}>{b.code} · {b.name}</option>)}
          </select>
        </Field>
        <div className="spacer" />
        <div className="row gap-sm" style={{ alignSelf: "flex-end" }}>
          <Button variant={tab === "3b" ? "primary" : "secondary"} onClick={() => setTab("3b")}>{tl("GSTR-3B & GSTR-1")}</Button>
          <Button variant={tab === "2b" ? "primary" : "secondary"} onClick={() => setTab("2b")}>{tl("GSTR-2B Reconciliation")}</Button>
        </div>
      </div></div>

      {error && <Alert>{error}</Alert>}
      {act.error && <Alert>{act.error}</Alert>}
      {act.notice && <Alert tone="good">{act.notice}</Alert>}

      {tab === "3b" && (loading ? <Loading /> : gstr3b && (
        <div className="stack">
          <Alert tone="info">{gstr3b.disclaimer}</Alert>
          <div className="grid grid-4">
            <div className="stat card"><div className="stat-label">{tl("Net IGST Payable")}</div><div className="stat-value">{money(gstr3b.netPayableIgst)}</div></div>
            <div className="stat card"><div className="stat-label">{tl("Net CGST Payable")}</div><div className="stat-value">{money(gstr3b.netPayableCgst)}</div></div>
            <div className="stat card"><div className="stat-label">{tl("Net SGST Payable")}</div><div className="stat-value">{money(gstr3b.netPayableSgst)}</div></div>
            <div className="stat card"><div className="stat-label">{tl("TCS Collected")}</div><div className="stat-value">{money(gstr3b.tcsCollected)}</div></div>
          </div>

          <div className="card">
            <div className="card-head"><h2>{tl("Table 3.1 — Outward supplies & Reverse Charge (RCM)")}</h2><span className="mono small muted">{tl("GSTIN:")}{" "}{gstr3b.gstin || tl("Not set")}{" "}{tl("· FP:")}{" "}{gstr3b.filingPeriod}</span></div>
            <div className="table-wrap"><table className="table">
              <thead><tr><th>{tl("Table")}</th><th>{tl("Nature of supplies")}</th><th className="num">{tl("Taxable")}</th><th className="num">{tl("IGST")}</th><th className="num">{tl("CGST")}</th><th className="num">{tl("SGST")}</th></tr></thead>
              <tbody>
                {gstr3b.outwardAndRcm.map((r) => (
                  <tr key={r.table}><td className="mono">{r.table}</td><td>{tl(r.description)}</td><td className="num">{money(r.taxableValue)}</td>
                    <td className="num">{money(r.igst)}</td><td className="num">{money(r.cgst)}</td><td className="num">{money(r.sgst)}</td></tr>
                ))}
              </tbody>
              <tfoot><tr><td colSpan={3}><strong>{tl("Total Output + RCM Tax")}</strong></td><td className="num"><strong>{money(gstr3b.totalOutputIgst)}</strong></td>
                <td className="num"><strong>{money(gstr3b.totalOutputCgst)}</strong></td><td className="num"><strong>{money(gstr3b.totalOutputSgst)}</strong></td></tr></tfoot>
            </table></div>
          </div>

          <div className="card">
            <div className="card-head"><h2>{tl("Table 4 — Eligible ITC")}</h2></div>
            <div className="table-wrap"><table className="table">
              <thead><tr><th>{tl("Table")}</th><th>{tl("Details")}</th><th className="num">{tl("Taxable")}</th><th className="num">{tl("IGST")}</th><th className="num">{tl("CGST")}</th><th className="num">{tl("SGST")}</th></tr></thead>
              <tbody>
                {gstr3b.eligibleItc.map((r) => (
                  <tr key={r.table}><td className="mono">{r.table}</td><td>{tl(r.description)}</td><td className="num">{money(r.taxableValue)}</td>
                    <td className="num">{money(r.igst)}</td><td className="num">{money(r.cgst)}</td><td className="num">{money(r.sgst)}</td></tr>
                ))}
              </tbody>
              <tfoot><tr><td colSpan={3}><strong>{tl("Total Eligible ITC")}</strong></td><td className="num"><strong>{money(gstr3b.totalItcIgst)}</strong></td>
                <td className="num"><strong>{money(gstr3b.totalItcCgst)}</strong></td><td className="num"><strong>{money(gstr3b.totalItcSgst)}</strong></td></tr></tfoot>
            </table></div>
          </div>
        </div>
      ))}

      {tab === "2b" && (
        <div className="stack">
          <div className="card"><div className="card-body stack">
            <div className="row wrap gap">
              <Field label="Upload GSTR-2B CSV">
                <input type="file" accept=".csv,text/csv" onChange={async (e) => { const f = e.target.files?.[0]; if (f) setCsv2b(await f.text()); }} />
              </Field>
              <Field label="Tolerance (₹)"><input type="number" step="0.01" value={tol} onChange={(e) => setTol(e.target.value)} style={{ width: 100 }} /></Field>
              <div style={{ alignSelf: "flex-end" }}><Button variant="primary" busy={act.busy} onClick={() => void run2b()}>{tl("Reconcile GSTR-2B")}</Button></div>
            </div>
            <Field label="GSTR-2B CSV (supplier_gstin, invoice_number, invoice_date, taxable_value, cgst, sgst, igst)">
              <textarea rows={6} className="mono" value={csv2b} onChange={(e) => setCsv2b(e.target.value)} />
            </Field>
          </div></div>

          {recon && (
            <div className="stack">
              <div className="grid grid-4">
                <div className="stat card"><div className="stat-label">{tl("Matched")}</div><div className="stat-value">{recon.matchedCount}</div></div>
                <div className="stat card"><div className="stat-label">{tl("Value Mismatch")}</div><div className="stat-value">{recon.mismatchCount}</div></div>
                <div className="stat card"><div className="stat-label">{tl("Missing in 2B (ITC Risk)")}</div><div className="stat-value text-bad">{recon.missingIn2bCount}</div></div>
                <div className="stat card"><div className="stat-label">{tl("At-Risk ITC")}</div><div className="stat-value text-bad">{money(recon.atRiskItc)}</div></div>
              </div>
              <div className="card"><div className="table-wrap"><table className="table">
                <thead><tr><th>{tl("Status")}</th><th>{tl("Supplier GSTIN")}</th><th>{tl("Supplier")}</th><th>{tl("Invoice")}</th><th>{tl("Date")}</th><th className="num">{tl("Books tax")}</th><th className="num">{tl("2B tax")}</th><th className="num">{tl("Diff")}</th></tr></thead>
                <tbody>
                  {recon.rows.map((r, i) => (
                    <tr key={i}>
                      <td><Badge tone={r.status === "Matched" ? "good" : r.status === "MissingIn2B" ? "bad" : "warn"}>{r.status}</Badge></td>
                      <td className="mono">{r.supplierGstin}</td>
                      <td>{r.supplierName || "—"}</td>
                      <td className="mono">{r.supplierInvoiceId ? <Link href={`${c.path}/supplier-invoices/${r.supplierInvoiceId}`}>{r.invoiceNumber}</Link> : r.invoiceNumber}</td>
                      <td>{r.invoiceDate ? date(r.invoiceDate) : "—"}</td>
                      <td className="num">{money(r.booksTax)}</td>
                      <td className="num">{money(r.portalTax)}</td>
                      <td className="num">{money(r.difference)}</td>
                    </tr>
                  ))}
                </tbody>
              </table></div></div>
            </div>
          )}
        </div>
      )}
    </div>
  );
}
