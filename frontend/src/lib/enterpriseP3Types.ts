import type { DocAudit, SalesLine } from "./types";

export type PurchaseContractStatus = "Draft" | "PendingApproval" | "Active" | "Closed" | "Cancelled";
export const CONTRACT_STATUS: Record<PurchaseContractStatus, { label: string; tone: "neutral" | "good" | "warn" | "bad" | "info" }> = {
  Draft: { label: "Draft", tone: "neutral" }, PendingApproval: { label: "Pending approval", tone: "warn" }, Active: { label: "Active", tone: "good" },
  Closed: { label: "Closed", tone: "info" }, Cancelled: { label: "Cancelled", tone: "bad" },
};
export type PurchaseContractLine = {
  id: string; lineNo: number; itemId: string | null; description: string; accountId: string | null; uom: string; quantity: number; rate: number;
  gstRate: number; releasedQuantity: number; remainingQuantity: number;
};
export type ContractRelease = { purchaseOrderId: string; poNumber: string | null; orderDate: string; status: string; contractLineNo: number; quantity: number };
export type PurchaseContract = DocAudit & {
  id: string; number: string | null; branchId: string; supplierId: string; supplierName: string; contractDate: string; validFrom: string; validTo: string;
  supplierReference: string | null; status: PurchaseContractStatus; terms: string | null; notes: string | null; totalValue: number; releasedValue: number;
  lines: PurchaseContractLine[]; releases: ContractRelease[];
};

export type ProfitCentre = { id: string; code: string; name: string; responsiblePerson: string | null; description: string | null; isActive: boolean; costCentreCount: number };
export type ProfitCentreReport = {
  from: string; to: string; totalIncome: number; totalExpense: number; netProfit: number; method: string;
  profitCentres: { profitCentreId: string | null; code: string; name: string; income: number; expense: number; netProfit: number; marginPercent: number | null;
    costCentres: string[]; lines: { accountCode: string; accountName: string; type: string; amount: number }[] }[];
};
export type InternalOrderStatus = "Created" | "Released" | "TechnicallyComplete" | "Closed";
export const ORDER_STATUS: Record<InternalOrderStatus, { label: string; tone: "neutral" | "good" | "warn" | "bad" | "info" }> = {
  Created: { label: "Created", tone: "neutral" }, Released: { label: "Released", tone: "good" },
  TechnicallyComplete: { label: "Technically complete", tone: "warn" }, Closed: { label: "Closed", tone: "info" },
};
export const ORDER_TYPES = ["Overhead", "Investment", "Marketing", "Event", "Maintenance", "Other"] as const;
export type InternalOrder = {
  id: string; code: string; name: string; orderType: string; costCentreId: string | null; costCentreCode: string | null; budget: number;
  startDate: string | null; endDate: string | null; status: InternalOrderStatus; description: string | null; actualCost: number; actualRevenue: number;
  netCost: number; remaining: number; utilisationPercent: number | null; createdAt: string; releasedAt: string | null; closedAt: string | null;
};
export type InternalOrderDetail = { order: InternalOrder; postings: { journalId: string; journalNumber: string | null; journalDate: string; accountCode: string; accountName: string; debit: number; credit: number; description: string | null }[] };

export type SalesContractStatus = "Draft" | "PendingApproval" | "Active" | "Closed" | "Cancelled";
export type SalesContract = DocAudit & {
  id: string; number: string | null; branchId: string; customerId: string; customerName: string; salespersonId: string | null; contractDate: string;
  validFrom: string; validTo: string; customerReference: string | null; status: SalesContractStatus; placeOfSupply: string | null; isInterState: boolean;
  taxableAmount: number; totalAmount: number; releasedValue: number; terms: string | null; notes: string | null;
  lines: { line: SalesLine; releasedQuantity: number; remainingQuantity: number }[];
  releases: { salesOrderId: string; orderNumber: string | null; orderDate: string; status: string; contractLineNo: number; quantity: number }[];
};
/** A sales contract in the shape the shared sales line editor takes. */
export type SalesContractDoc = Omit<SalesContract, "lines"> & { lines: SalesLine[] };
export const asSalesDoc = (c: SalesContract): SalesContractDoc => ({ ...c, lines: c.lines.map((l) => l.line) });

export type AbcClass = "A" | "B" | "C";
export type CycleCountPlan = { id: string | null; warehouseId: string; warehouseCode: string; warehouseName: string; daysA: number; daysB: number; daysC: number; isActive: boolean; isDefault: boolean };
export type CycleCountDueList = {
  warehouseId: string; warehouseCode: string; asOf: string; plan: CycleCountPlan; skippedTrackedItems: number; method: string;
  items: { itemId: string; itemCode: string; itemName: string; unit: string; abcClass: AbcClass; issueValue12M: number; onHand: number;
    lastCounted: string | null; nextDue: string; isDue: boolean; onOpenSheet: boolean }[];
};
export type CycleCountStatus = "Open" | "Submitted" | "Cancelled";
export const COUNT_STATUS: Record<CycleCountStatus, { label: string; tone: "neutral" | "good" | "warn" | "bad" | "info" }> = {
  Open: { label: "Open", tone: "warn" }, Submitted: { label: "Submitted", tone: "good" }, Cancelled: { label: "Cancelled", tone: "neutral" },
};
export type CycleCount = {
  id: string; number: string | null; branchId: string; warehouseId: string; warehouseCode: string; countDate: string; status: CycleCountStatus; blind: boolean;
  notes: string | null; lineCount: number; countedLines: number; varianceLines: number; adjustmentId: string | null; adjustmentNumber: string | null;
  adjustmentStatus: string | null; adjustmentValue: number | null; createdAt: string;
  lines: { id: string; lineNo: number; itemId: string; itemCode: string; itemName: string; unit: string; abcClass: AbcClass; bookQuantity: number | null;
    countedQuantity: number | null; difference: number | null; unitCost: number | null; note: string | null }[];
};
