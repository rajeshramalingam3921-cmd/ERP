// P2.17 manufacturing and quality reports.
export type GenealogyEvent = { date: string; sourceType: string; sourceId: string; number: string | null; quantity: number; party: string | null };
export type GenealogyNode = {
  key: string; itemId: string; itemCode: string; itemName: string; batchNo: string | null; level: number; traced: boolean;
  quantityIn: number; quantityOut: number; events: GenealogyEvent[];
};
export type GenealogyLink = { fromKey: string; toKey: string; productionOrderId: string; orderNumber: string | null; date: string; componentQuantity: number; finishedQuantity: number };
export type GenealogyReport = {
  itemId: string; itemCode: string; itemName: string; batchNo: string; direction: "Backward" | "Forward"; nodes: GenealogyNode[]; links: GenealogyLink[]; truncated: boolean;
};

export type YieldRow = {
  key: string; orderId: string | null; code: string; name: string; orders: number; planned: number; good: number; scrap: number; yieldPercent: number | null;
  attainmentPercent: number | null; materialCost: number; totalCost: number; costPerGoodUnit: number | null;
};
export type WipRow = { orderId: string; number: string | null; itemCode: string; itemName: string; orderDate: string; plannedDate: string | null; planned: number; materialCost: number; daysOpen: number; onHold: boolean };
export type YieldReport = {
  from: string; to: string; branchId: string | null; groupBy: "Item" | "Order"; rows: YieldRow[]; orders: number; planned: number; good: number; scrap: number;
  yieldPercent: number | null; attainmentPercent: number | null; materialCost: number; totalCost: number; wip: WipRow[]; wipValue: number; wipLedgerBalance: number | null; asOf: string;
};

export type RejectionRow = {
  key: string; code: string; name: string; lots: number; lotsRejected: number; lotsPartial: number; inspected: number; accepted: number; rejected: number;
  rejectionPercent: number | null; ncrs: number;
};
export type RejectionReport = {
  from: string; to: string; branchId: string | null; groupBy: "Supplier" | "Item" | "Origin"; rows: RejectionRow[]; lots: number; inspected: number; accepted: number;
  rejected: number; rejectionPercent: number | null; ncrs: number;
};

export const SOURCE_LABEL: Record<string, string> = {
  GoodsReceipt: "Goods receipt", ProductionIssue: "Issued to production", ProductionReceipt: "Produced", Delivery: "Delivered", StockAdjustment: "Stock adjustment",
  StockTransfer: "Transfer", JobWorkDispatch: "Sent for job work", JobWorkReceipt: "Back from job work", PosCogs: "POS sale", CustomerNote: "Sales return",
  SupplierDebitNote: "Returned to supplier",
};
export const pct = (n: number | null) => (n === null ? "—" : `${n.toFixed(2)}%`);
