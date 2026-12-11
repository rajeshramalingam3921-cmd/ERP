"use client";
import { money } from "@/lib/format";
import type { ProvisionLine } from "@/lib/hrTypes";
import { Empty } from "./ui";

/** Per-employee provision lines: required liability, amount held on the provision ledger and the change a run posts. */
export function ProvisionTable({ lines, required, previous, change }: { lines: ProvisionLine[]; required: number; previous: number; change: number }) {
  if (lines.length === 0) return <Empty title="No employees with a liability or a balance." />;
  return (
    <div className="table-wrap"><table>
      <thead><tr><th>Employee</th><th className="num">Wage</th><th className="num">Service (yrs)</th><th className="num">Leave days</th><th>Eligible</th>
        <th className="num">Required</th><th className="num">Held</th><th className="num">Change</th><th>Basis</th></tr></thead>
      <tbody>{lines.map((l) => (
        <tr key={l.employeeId}><td>{l.employeeCode} · {l.employeeName}</td><td className="num">{money(l.wage)}</td><td className="num">{l.serviceYears}</td>
          <td className="num">{l.days || ""}</td><td>{l.eligible ? "Yes" : "No"}</td><td className="num">{money(l.required)}</td><td className="num">{money(l.previous)}</td>
          <td className="num"><strong>{money(l.change)}</strong></td><td className="small muted">{l.basis}</td></tr>
      ))}</tbody>
      <tfoot><tr><td colSpan={5}>Total</td><td className="num">{money(required)}</td><td className="num">{money(previous)}</td><td className="num"><strong>{money(change)}</strong></td><td /></tr></tfoot>
    </table></div>
  );
}

