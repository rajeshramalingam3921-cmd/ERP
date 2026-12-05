import type { CompanyCtx } from "@/lib/company";
import { money } from "@/lib/format";
import { METHOD_LABEL, type AssetTransaction } from "@/lib/hrTypes";

export const TX_LABEL: Record<string, string> = {
  Capitalisation: "Capitalisation", Transfer: "Transfer", Impairment: "Impairment", Disposal: "Disposal / sale", Revision: "Depreciation revision",
};

const acc = (c: CompanyCtx, id: string | null) => {
  const a = c.accounts.find((x) => x.id === id);
  return a ? `${a.code} ${a.name}` : "";
};

/** One-line description of what an asset transaction does. */
export function txSummary(t: AssetTransaction, c: CompanyCtx): string {
  switch (t.type) {
    case "Capitalisation":
      return `Cost ${money(t.amount)} credited to ${acc(c, t.creditAccountId)}` + (t.openingAccumulated > 0 ? `; ${money(t.openingAccumulated)} depreciation brought in` : "");
    case "Transfer": {
      const parts: string[] = [];
      if (t.toBranchId) parts.push(`to ${c.branches.find((b) => b.id === t.toBranchId)?.name ?? "another branch"}`);
      if (t.toLocation) parts.push(`location ${t.toLocation}`);
      if (t.toCustodianId) parts.push("new custodian");
      if (t.clearCustodian) parts.push("no custodian");
      return `Move ${parts.join(", ")}`;
    }
    case "Impairment":
      return `Write down ${money(t.amount)} to ${acc(c, t.expenseAccountId)}`;
    case "Disposal":
      return t.amount > 0 ? `Sold for ${money(t.amount)} into ${acc(c, t.proceedsAccountId)}` : "Scrapped with no proceeds";
    case "Revision":
      return `${t.method ? METHOD_LABEL[t.method] : ""}${t.usefulLifeMonths ? `, ${t.usefulLifeMonths} months` : ""}${t.wdvRate ? `, ${t.wdvRate}% a year` : ""}; residual ${money(t.residualValue ?? 0)}`;
  }
}
