import type { DocAudit } from "./types";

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
