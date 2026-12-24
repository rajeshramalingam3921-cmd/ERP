"use client";
import { money } from "@/lib/format";
import type { ProvisionLine } from "@/lib/hrTypes";
import { Empty } from "./ui";
import { useT } from "@/lib/i18n";

/** Per-employee provision lines: required liability, amount held on the provision ledger and the change a run posts. */
export function ProvisionTable({ lines, required, previous, change }: { lines: ProvisionLine[]; required: number; previous: number; change: number }) {
  const tl = useT();
  if (lines.length === 0) return <Empty title="No employees with a liability or a balance." />;
  return (
    <div className="table-wrap"><table>
      <thead><tr><th>{tl("Employee")}</th><th className="num">{tl("Wage")}</th><th className="num">{tl("Service (yrs)")}</th><th className="num">{tl("Leave days")}</th><th>{tl("Eligible")}</th>
        <th className="num">{tl("Required")}</th><th className="num">{tl("Provision held")}</th><th className="num">{tl("Change")}</th><th>{tl("Basis")}</th></tr></thead>
      <tbody>{lines.map((l) => (
        <tr key={l.employeeId}><td>{l.employeeCode} · {l.employeeName}</td><td className="num">{money(l.wage)}</td><td className="num">{l.serviceYears}</td>
          <td className="num">{l.days || ""}</td><td>{l.eligible ? tl("Yes") : tl("No")}</td><td className="num">{money(l.required)}</td><td className="num">{money(l.previous)}</td>
          <td className="num"><strong>{money(l.change)}</strong></td><td className="small muted">{l.basis}</td></tr>
      ))}</tbody>
      <tfoot><tr><td colSpan={5}>{tl("Total")}</td><td className="num">{money(required)}</td><td className="num">{money(previous)}</td><td className="num"><strong>{money(change)}</strong></td><td /></tr></tfoot>
    </table></div>
  );
}

