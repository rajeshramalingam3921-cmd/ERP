export type TallyXmlImportError = { index: number; kind: string; name: string; message: string };
export type TallyXmlImportResult = {
  dryRun: boolean;
  accountsImported: number;
  customersImported: number;
  suppliersImported: number;
  itemsImported: number;
  skippedDuplicates: number;
  errors: TallyXmlImportError[];
};

/** A closing balance: debit positive, credit negative. */
export type TallyBalance = { name: string; balance: number };
export type TallyBackupPreview = {
  companyName: string; from: string; to: string; accounts: number; customers: number; suppliers: number; items: number;
  vouchers: { type: string; count: number; amount: number }[]; cancelledVouchers: number; vouchersOutsideBooks: number;
  groups: TallyBalance[]; cashAndBank: TallyBalance[]; openingDifference: number; openingStock: number;
  itemsWithoutGstRate: number; itemsWithoutHsn: number; partiesWithOtherBills: number;
  notes: { name: string; kind: string; value: string }[]; blocked: string | null;
};
export type TallyUndoPreview = {
  importedAt: string; importedBy: string | null; journals: number; accounts: number; customers: number; suppliers: number; items: number; changed: number; blocked: string | null;
};
export type TallyImportStatus = {
  state: "None" | "Running" | "Done" | "Failed"; entered: number; total: number; error: string | null;
  result: { accounts: number; customers: number; suppliers: number; items: number; vouchers: number; balancesCompared: number; openingDifference: number } | null;
};

export type JobWorkStatus = "Draft" | "Dispatched" | "PartiallyReceived" | "Completed" | "Cancelled";
export type JobWorkMaterialKind = "Input" | "CapitalGoods";

export type JobWorkLine = {
  id: string; lineNo: number; itemId: string; itemCode: string; itemName: string;
  quantity: number; unitCost: number; totalCost: number; notes: string | null;
};
export type JobWorkReceipt = {
  id: string; receiptNumber: string; receiptDate: string; receivedQuantity: number; scrapQuantity: number;
  processingCharges: number; unitCost: number; totalCost: number; journalId: string | null; notes: string | null;
};
export type JobWorkOrder = {
  id: string; number: string; branchId: string; supplierId: string; supplierName: string; supplierGstin: string | null;
  sourceWarehouseId: string; sourceWarehouseName: string; targetWarehouseId: string; targetWarehouseName: string;
  finishedItemId: string; finishedItemCode: string; finishedItemName: string; plannedOutputQty: number; receivedOutputQty: number;
  dispatchDate: string; materialKind: JobWorkMaterialKind; statutoryReturnBy: string; isOverdue: boolean;
  status: JobWorkStatus; dispatchJournalId: string | null; totalDispatchedCost: number; totalReceivedCost: number;
  totalProcessingCharges: number; processingExpenseAccountId: string | null; notes: string | null;
  lines: JobWorkLine[]; receipts: JobWorkReceipt[];
};
export type Itc04Row = {
  challanNumber: string; dispatchDate: string; jobWorkerName: string; jobWorkerGstin: string | null;
  materialKind: JobWorkMaterialKind; statutoryReturnBy: string; isOverdue: boolean; finishedItem: string;
  dispatchedValue: number; plannedOutputQty: number; receivedOutputQty: number; pendingOutputQty: number;
  receivedValue: number; processingCharges: number; status: JobWorkStatus;
};
export type Itc04Report = {
  from: string; to: string; totalChallans: number; overdueChallans: number;
  totalDispatchedValue: number; totalReceivedValue: number; pendingValueWithJobWorkers: number;
  rows: Itc04Row[];
};

export type ProjectStatus = "Planned" | "Active" | "OnHold" | "Completed" | "Cancelled";
export type ProjectMilestone = {
  id: string; title: string; dueDate: string; billingAmount: number;
  isCompleted: boolean; completedOn: string | null; salesInvoiceId: string | null; notes: string | null;
};
export type ProjectView = {
  id: string; code: string; name: string; branchId: string | null; customerId: string | null; customerName: string | null;
  costCentreId: string | null; costCentreCode: string | null; costCentreName: string | null;
  status: ProjectStatus; startDate: string; targetEndDate: string | null; actualEndDate: string | null;
  contractValue: number; budgetCost: number; notes: string | null; milestones: ProjectMilestone[];
};
export type ProjectProfitabilityRow = {
  projectId: string; code: string; name: string; customerName: string | null; costCentreCode: string | null;
  status: ProjectStatus; contractValue: number; budgetCost: number; actualRevenue: number; actualCost: number;
  grossMargin: number; marginPercent: number | null; budgetVariance: number; budgetUtilizationPercent: number | null;
  milestonesCompleted: number; milestonesTotal: number;
};
export type ProjectProfitabilityReport = {
  from: string; to: string; totalContractValue: number; totalBudgetCost: number;
  totalActualRevenue: number; totalActualCost: number; totalGrossMargin: number;
  rows: ProjectProfitabilityRow[];
};

export type ConsolidatedCompanyHeader = { id: string; code: string; name: string };
export type ConsolidatedRow = {
  accountCode: string; accountName: string; type: string;
  byCompany: Record<string, number>; combinedTotal: number; elimination: number; consolidatedNet: number;
};
export type ConsolidationReport = {
  reportType: string; from: string; to: string;
  companies: ConsolidatedCompanyHeader[]; rows: ConsolidatedRow[];
  totalIncome: number; totalExpense: number; netProfit: number;
  totalAssets: number; totalLiabilitiesAndEquity: number;
};
