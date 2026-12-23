import type { CompanyCtx } from "@/lib/company";
import { money } from "@/lib/format";
import { METHOD_LABEL, type AssetTransaction } from "@/lib/hrTypes";
import type { useT } from "@/lib/i18n";

export const TX_LABEL: Record<string, string> = {
  Capitalisation: "Capitalisation", Transfer: "Transfer", Impairment: "Impairment", Disposal: "Disposal / sale", Revision: "Depreciation revision",
};

const acc = (c: CompanyCtx, id: string | null) => {
  const a = c.accounts.find((x) => x.id === id);
  return a ? `${a.code} ${a.name}` : "";
};

/** One-line description of what an asset transaction does. */
export function txSummary(t: AssetTransaction, c: CompanyCtx, tl: ReturnType<typeof useT>): string {
  switch (t.type) {
    case "Capitalisation":
      return tl("Cost {amount} credited to {account}", { amount: money(t.amount), account: acc(c, t.creditAccountId) }) + (t.openingAccumulated > 0 ? tl("; {amount} depreciation brought in", { amount: money(t.openingAccumulated) }) : "");
    case "Transfer": {
      const parts: string[] = [];
      if (t.toBranchId) parts.push(tl("to {branch}", { branch: c.branches.find((b) => b.id === t.toBranchId)?.name ?? tl("another branch") }));
      if (t.toLocation) parts.push(tl("location {name}", { name: t.toLocation }));
      if (t.toCustodianId) parts.push(tl("new custodian"));
      if (t.clearCustodian) parts.push(tl("no custodian"));
      return tl("Move: {details}", { details: parts.join(", ") });
    }
    case "Impairment":
      return tl("Write down {amount} to {account}", { amount: money(t.amount), account: acc(c, t.expenseAccountId) });
    case "Disposal":
      return t.amount > 0 ? tl("Sold for {amount} into {account}", { amount: money(t.amount), account: acc(c, t.proceedsAccountId) }) : tl("Scrapped with no proceeds");
    case "Revision":
      return [t.method ? tl(METHOD_LABEL[t.method]) : "", t.usefulLifeMonths ? tl("{months} months", { months: t.usefulLifeMonths }) : "", t.wdvRate ? tl("{rate}% a year", { rate: t.wdvRate }) : "", tl("residual {amount}", { amount: money(t.residualValue ?? 0) })].filter(Boolean).join(", ");
  }
}
