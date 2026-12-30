export type PriceListKind = "Sales" | "Purchase";
export type PriceListItem = { id: string; itemId: string; itemCode: string; itemName: string; minQuantity: number; rate: number; discountPercent: number };
export type PriceList = {
  id: string; code: string; name: string; kind: PriceListKind; validFrom: string | null; validTo: string | null;
  isDefault: boolean; isActive: boolean; notes: string | null; items: PriceListItem[];
};
export type ResolvedPrice = { itemId: string; rate: number; discountPercent: number; priceListId: string | null; priceListName: string | null; source: string };

export type ImportRowError = { rowNumber: number; code: string; message: string };
export type BulkImportResult = { entity: string; dryRun: boolean; totalRows: number; validRows: number; importedCount: number; skippedDuplicates: number; errors: ImportRowError[] };

export type Gstr3bRow = { table: string; description: string; taxableValue: number; igst: number; cgst: number; sgst: number };
export type Gstr3bReport = {
  gstin: string | null; filingPeriod: string; from: string; to: string;
  outwardAndRcm: Gstr3bRow[]; eligibleItc: Gstr3bRow[];
  totalOutputIgst: number; totalOutputCgst: number; totalOutputSgst: number;
  totalItcIgst: number; totalItcCgst: number; totalItcSgst: number;
  netPayableIgst: number; netPayableCgst: number; netPayableSgst: number;
  tcsCollected: number; disclaimer: string;
};
/** How a supplier bill compares with the GSTR-2B file: the API's status values. */
export const GSTR2B_LABEL = { Matched: "Matched", ValueMismatch: "Value mismatch", MissingInBooks: "Missing in books", MissingIn2B: "Missing in 2B" };
export type Gstr2bReconcileRow = {
  status: keyof typeof GSTR2B_LABEL;
  supplierGstin: string; supplierName: string; invoiceNumber: string; invoiceDate: string | null;
  booksTaxable: number; booksTax: number; portalTaxable: number; portalTax: number; difference: number; supplierInvoiceId: string | null;
};
export type Gstr2bReconcileReport = {
  from: string; to: string; matchedCount: number; mismatchCount: number; missingInBooksCount: number; missingIn2bCount: number;
  booksTotalTax: number; portalTotalTax: number; atRiskItc: number; rows: Gstr2bReconcileRow[];
};

export type CompanyCurrency = { id: string; code: string; name: string; symbol: string; decimalPlaces: number; isActive: boolean; latestRate: number | null; latestRateDate: string | null };
export type ExchangeRate = { id: string; currencyCode: string; effectiveDate: string; rateToBase: number; notes: string | null };
export type ForexGainLossResult = { journalId: string; journalNumber: string; gainLossAmount: number; kind: string };

export type CostCentreAccountLine = { accountId: string; accountCode: string; accountName: string; type: string; amount: number };
export type CostCentrePnlSummary = {
  costCentreId: string | null; code: string; name: string; isProfitCentre: boolean;
  income: number; expense: number; netProfit: number; marginPercent: number | null; lines: CostCentreAccountLine[];
};
export type CostCentrePnlReport = { from: string; to: string; branchId: string | null; totalIncome: number; totalExpense: number; netProfit: number; costCentres: CostCentrePnlSummary[] };

export type BomLine = { id: string; lineNo: number; componentItemId: string; componentCode: string; componentName: string; uom: string; quantity: number; scrapPercent: number; grossQuantity: number; notes: string | null };
export type Bom = {
  id: string; code: string; name: string; finishedItemId: string; finishedCode: string; finishedName: string; uom: string;
  outputQuantity: number; standardOverhead: number; isActive: boolean; notes: string | null; lines: BomLine[]; revision: number; changeControlled: boolean;
};
export type ProductionOrderStatus = "Draft" | "PendingApproval" | "Released" | "InProgress" | "Completed" | "Cancelled";
export type ProductionOrderComponent = {
  id: string; lineNo: number; componentItemId: string; componentCode: string; componentName: string; uom: string;
  plannedQuantity: number; issuedQuantity: number; batchNo: string | null; serialNos: string[]; actualCost: number;
};
export type ProductionOrder = {
  id: string; number: string | null; branchId: string; bomId: string; bomCode: string;
  finishedItemId: string; finishedCode: string; finishedName: string;
  sourceWarehouseId: string; sourceWarehouseCode: string; targetWarehouseId: string; targetWarehouseCode: string;
  orderDate: string; plannedDate: string | null; completedDate: string | null;
  plannedQuantity: number; completedQuantity: number; scrapQuantity: number;
  overheadCost: number; overheadAccountId: string | null; actualMaterialCost: number; totalProductionCost: number; unitCost: number;
  finishedBatchNo: string | null; finishedExpiryDate: string | null; finishedSerialNos: string[];
  status: ProductionOrderStatus; issueJournalId: string | null; completionJournalId: string | null; notes: string | null; createdAt: string;
  components: ProductionOrderComponent[];
  onHold: boolean; holdReason: string | null; heldAt: string | null; rescheduleCount: number; backflushed?: boolean;
  createdBy: string | null; submittedBy: string | null; submittedAt: string | null; approvedBy: string | null; approvedAt: string | null;
  rejectionReason: string | null; plannedCost: number | null;
};
export type MrpRow = {
  itemId: string; itemCode: string; itemName: string; uom: string; hasBom: boolean; bomCode: string | null;
  salesDemand: number; bomComponentDemand: number; reorderTarget: number; grossRequirement: number;
  onHand: number; onOrderPurchase: number; onOrderProduction: number; netShortage: number; suggestedAction: string;
  level: number; productionComponentDemand: number; drivenBy: string[] | null;
};
export type MrpReport = { asOf: string; shortageCount: number; rows: MrpRow[]; levels: number; levelsCapped: boolean };

export type WarehouseBin = {
  id: string; warehouseId: string; warehouseCode: string; code: string; zone: string | null; aisle: string | null;
  rack: string | null; bin: string | null; maxCapacity: number | null; isActive: boolean; notes: string | null; assignedItemCount: number;
  storedQuantity: number; utilisationPercent: number | null;
};

export type BinStockRow = {
  binId: string; binCode: string; warehouseId: string; warehouseCode: string; itemId: string; itemCode: string; itemName: string;
  quantity: number; binMaxCapacity: number | null; binUtilisationPercent: number | null;
};

export type UnbinnedStockRow = {
  warehouseId: string; warehouseCode: string; itemId: string; itemCode: string; itemName: string;
  warehouseQuantity: number; binnedQuantity: number; unbinnedQuantity: number; defaultBinId: string | null; defaultBinCode: string | null;
};

export type BinMovementView = {
  id: string; movementDate: string; kind: string; warehouseId: string; warehouseCode: string;
  itemId: string; itemCode: string; itemName: string; fromBinId: string | null; fromBinCode: string | null;
  toBinId: string | null; toBinCode: string | null; quantity: number; reference: string | null; notes: string | null; createdAt: string;
};

/** people: active users who hold the role now. */
export type WorkflowStep = { id: string; stepOrder: number; roleId: string; roleName: string; label: string; people: number };
/** warnings: why documents could wait for nobody. */
export type ApprovalWorkflow = { id: string; documentType: string; name: string; minAmount: number; maxAmount: number | null; isActive: boolean; steps: WorkflowStep[]; warnings: string[] };
export type ApprovalDelegation = {
  id: string; delegatorUserId: string; delegatorName: string; delegateUserId: string; delegateName: string;
  documentType: string | null; validFrom: string; validTo: string; reason: string | null; isActive: boolean;
};

// P2.13 standard costing
export type StandardCostStatus = "Draft" | "Released" | "Cancelled";
export interface StandardCostLine {
  lineNo: number; kind: "Material" | "Operation" | "Overhead"; componentItemId: string | null; componentCode: string | null; workCentreId: string | null;
  description: string; quantity: number; unitCost: number; amount: number; costSource: "Standard" | "RollUp" | "MovingAverage" | "LastReceipt" | "Rate" | "None";
}
export interface StandardCost {
  id: string; itemId: string; itemCode: string; itemName: string; bomId: string | null; bomCode: string | null; effectiveFrom: string; status: StandardCostStatus;
  source: "RollUp" | "Manual"; lotSize: number; materialCost: number; conversionCost: number; overheadCost: number; totalCost: number; notes: string | null;
  createdBy: string | null; createdAt: string; releasedBy: string | null; releasedAt: string | null; hasMissingCosts: boolean; lines: StandardCostLine[];
}
export interface StandardCostVarianceRow {
  itemId: string; itemCode: string; itemName: string; kind: "Purchase" | "Production"; quantity: number; actualValue: number; standardValue: number; variance: number;
  variancePercent: number | null;
}
export interface StandardCostVarianceReport {
  from: string; to: string; rows: StandardCostVarianceRow[]; purchasePriceVariance: number; productionVariance: number; itemsWithoutStandard: number;
}
