"use client";
import Link from "@/components/Link";
import { Fragment } from "react";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { money } from "@/lib/format";
import type { StatementLine } from "@/lib/types";
import { useT } from "@/lib/i18n";

/** A statement section (e.g. Income, Assets) grouped by parent group, each line drilling into the ledger. */
export function StatementSection({ title, lines, total, extra, from, to, branchId }: {
  title: string; lines: StatementLine[]; total: number; extra?: { label: string; amount: number }[]; from: string; to: string; branchId: string;
}) {
  const tl = useT();
  const c = useCompany();
  const groups = [...new Set(lines.map((l) => l.groupName ?? ""))];
  return (
    <div className="card">
      <div className="card-head"><h2>{title}</h2><strong className="num">₹{money(total)}</strong></div>
      <table><tbody>
        {groups.map((g) => (
          <Fragment key={`g-${g}`}>
            {g && <tr className="group-row"><td colSpan={2}>{g}</td><td className="num">{money(lines.filter((l) => (l.groupName ?? "") === g).reduce((s, l) => s + l.amount, 0))}</td></tr>}
            {lines.filter((l) => (l.groupName ?? "") === g).map((l) => (
              <tr key={l.accountId}>
                <td className="mono indent-1">{l.code}</td>
                <td><Link href={`${c.path}/reports/ledger${qs({ account: l.accountId, from, to, branchId })}`}>{l.name}</Link></td>
                <td className="num">{money(l.amount)}</td>
              </tr>
            ))}
          </Fragment>
        ))}
        {extra?.map((e) => <tr key={e.label}><td /><td>{tl(e.label)}</td><td className="num">{money(e.amount)}</td></tr>)}
        {lines.length === 0 && !extra?.length && <tr><td colSpan={3} className="muted">{tl("Nothing posted.")}</td></tr>}
      </tbody>
      <tfoot><tr><td colSpan={2}>{tl("Total")}{" "}{title.toLowerCase()}</td><td className="num">{money(total)}</td></tr></tfoot></table>
    </div>
  );
}
