export type UserInfo = { id: string; email: string; fullName: string; isSystemAdmin: boolean };
export type Membership = { id: string; code: string; name: string; permissions: string[]; allBranches: boolean };
export type Me = { user: UserInfo; companies: Membership[] };

export type Company = {
  id: string; code: string; name: string; legalName?: string | null; gstin?: string | null; pan?: string | null;
  stateCode?: string | null; address?: string | null; baseCurrency: string; financialYearStartMonth: number;
  requireJournalApproval: boolean; requirePurchaseApproval: boolean; requirePaymentApproval: boolean; requireSalesOrderApproval: boolean; purchasePriceTolerancePercent: number; isActive: boolean; disabledModules?: string;
  inventoryValuationMethod: "WeightedAverage" | "Fifo"; requireStockAdjustmentApproval: boolean;
  hardStockReservations?: boolean;
};
export type Branch = { id: string; code: string; name: string; gstin?: string | null; stateCode?: string | null; address?: string | null; isHeadOffice: boolean; isActive: boolean };
export type Department = { id: string; code: string; name: string; isActive: boolean };
export type CostCentre = { id: string; code: string; name: string; isProfitCentre: boolean; isActive: boolean; profitCentreId?: string | null };
export type Period = { id: string; name: string; startDate: string; endDate: string; status: "Open" | "Closed" };
export type FinancialYear = { id: string; code: string; startDate: string; endDate: string; status: "Open" | "Closed"; periods: Period[] };

export const ACCOUNT_TYPES = ["Asset", "Liability", "Equity", "Income", "Expense"] as const;
export type AccountType = (typeof ACCOUNT_TYPES)[number];
/** Every AccountSubtype of the API, with the words shown for it. */
export const ACCOUNT_SUBTYPE_LABEL: Record<string, string> = {
  None: "None", Cash: "Cash", Bank: "Bank", Receivable: "Receivables", Payable: "Payables", Inventory: "Inventory", TaxInput: "Input tax", TaxOutput: "Output tax",
  RetainedEarnings: "Retained earnings", OpeningBalance: "Opening balance", InputCgst: "Input CGST", InputSgst: "Input SGST", InputIgst: "Input IGST", OutputCgst: "Output CGST",
  OutputSgst: "Output SGST", OutputIgst: "Output IGST", GrniClearing: "GRNI clearing", PurchasePriceVariance: "Purchase price variance", CostOfGoodsSold: "Cost of goods sold",
  InventoryAdjustment: "Inventory adjustment", TdsPayable: "TDS payable", TdsReceivable: "TDS receivable", GoodsInTransit: "Goods in transit", LandedCostClearing: "Landed cost clearing",
  TcsPayable: "TCS payable", WorkInProgress: "Work in progress", ForexGainLoss: "Forex gain / loss", JobWorkStock: "Stock with job workers",
};
export type Account = {
  id: string; code: string; name: string; type: AccountType; subtype: string; parentId: string | null;
  isGroup: boolean; isSystem: boolean; isActive: boolean; description?: string | null;
  cashFlowCategory?: "Operating" | "Investing" | "Financing" | null;
};

export type JournalStatus = "Draft" | "PendingApproval" | "Posted" | "Reversed" | "Cancelled";
export type JournalType = "Manual" | "Opening" | "Reversal" | "System";
export type JournalLine = { id: string; lineNo: number; accountId: string; accountCode: string; accountName: string; costCentreId: string | null; debit: number; credit: number; description: string | null;
  partyType?: "Supplier" | "Customer" | "Employee" | null; partyId?: string | null; partyName?: string | null; internalOrderId?: string | null };
export type Journal = {
  id: string; number: string | null; branchId: string; branchCode: string; journalDate: string; type: JournalType; status: JournalStatus;
  narration: string; reference: string | null; sourceType: string; sourceId: string | null; totalDebit: number; totalCredit: number;
  reversalOfId: string | null; reversedById: string | null; rejectionReason: string | null; autoReverseOn: string | null;
  createdBy: string | null; createdByName: string | null; createdAt: string; submittedBy: string | null; submittedAt: string | null;
  approvedBy: string | null; approvedByName: string | null; approvedAt: string | null; postedBy: string | null; postedByName: string | null; postedAt: string | null;
  lines: JournalLine[];
};
export type JournalSummary = { id: string; number: string | null; branchId: string; journalDate: string; type: JournalType; status: JournalStatus; narration: string; reference: string | null; totalDebit: number; createdAt: string };
export type Paged<T> = { items: T[]; page: number; pageSize: number; total: number };

export type TrialBalanceRow = { accountId: string; code: string; name: string; type: AccountType; openingDebit: number; openingCredit: number; periodDebit: number; periodCredit: number; closingDebit: number; closingCredit: number };
export type TrialBalance = { from: string; to: string; rows: TrialBalanceRow[]; totalOpeningDebit: number; totalOpeningCredit: number; totalPeriodDebit: number; totalPeriodCredit: number; totalClosingDebit: number; totalClosingCredit: number; isBalanced: boolean };
export type LedgerEntry = { journalId: string; number: string | null; date: string; narration: string; description: string | null; sourceType: string; debit: number; credit: number; balance: number };
/** One page of an account ledger; totals and closing balance cover the whole period, pageOpeningBalance is the balance brought forward. */
export type AccountLedger = { accountId: string; code: string; name: string; type: AccountType; from: string; to: string; openingBalance: number; entries: LedgerEntry[]; totalDebit: number; totalCredit: number; closingBalance: number;
  page: number; pageSize: number; totalLines: number; totalPages: number; pageOpeningBalance: number; pageClosingBalance: number };
export type StatementLine = { accountId: string; code: string; name: string; groupName: string | null; amount: number };
export type ProfitAndLoss = { from: string; to: string; income: StatementLine[]; expenses: StatementLine[]; totalIncome: number; totalExpenses: number; netProfit: number };
export type BalanceSheet = { asOf: string; assets: StatementLine[]; liabilities: StatementLine[]; equity: StatementLine[]; retainedProfitPriorYears: number; profitCurrentYear: number; totalAssets: number; totalLiabilities: number; totalEquity: number; isBalanced: boolean };
export type Dashboard = {
  from: string; to: string; cashBalance: number; bankBalance: number; receivables: number; payables: number; income: number; expenses: number; netProfit: number;
  pendingApprovals: number; drafts: number; trend: { month: string; income: number; expenses: number }[];
  recent: { id: string; number: string | null; date: string; narration: string; status: JournalStatus; amount: number }[];
  topExpenses: StatementLine[];
};

export type RoleGrantView = { roleId: string; roleName: string; branchId: string | null };
export type CompanyUser = { id: string; email: string; fullName: string; isActive: boolean; lastLoginAt: string | null; roles: RoleGrantView[] };
export type Role = { id: string; name: string; description: string | null; isSystem: boolean; approvalLimit: number | null; permissions: string[] };
export type PermissionInfo = { code: string; description: string };
export type AuditLog = { id: number; timestamp: string; userId: string | null; action: string; entityType: string; entityId: string | null; data: string | null; correlationId: string | null; ipAddress: string | null };

// ---------------------------------------------------------------- purchasing
export type Supplier = {
  id: string; code: string; name: string; legalName: string | null; gstin: string | null; pan: string | null; stateCode: string | null; address: string | null;
  email: string | null; phone: string | null; paymentTermsDays: number; payableAccountId: string; isActive: boolean; createdAt: string;
  gstTreatment: SupplierGstTreatment; deducteeType: DeducteeType; tdsSectionId: string | null;
};
export type DocAudit = { createdBy: string | null; createdAt: string; approvedBy?: string | null; approvedAt?: string | null; rejectionReason?: string | null };

export type RequisitionLine = { id: string; lineNo: number; description: string; quantity: number; uom: string; estimatedRate: number; accountId: string | null; orderedQuantity: number };
export type Requisition = DocAudit & {
  id: string; number: string | null; branchId: string; requisitionDate: string; requiredBy: string | null;
  status: "Draft" | "PendingApproval" | "Approved" | "Rejected" | "Closed" | "Cancelled"; notes: string | null; estimatedTotal: number; lines: RequisitionLine[];
};

export type PurchaseOrderLine = {
  id: string; lineNo: number; itemId: string | null; requisitionLineId: string | null; contractLineId?: string | null; description: string; accountId: string; quantity: number; uom: string; rate: number; gstRate: number;
  taxableAmount: number; taxAmount: number; receivedQuantity: number; invoicedQuantity: number; unitFactor?: number;
};
export type PurchaseOrder = DocAudit & {
  id: string; number: string | null; branchId: string; supplierId: string; supplierName: string; orderDate: string; expectedDate: string | null;
  status: "Draft" | "PendingApproval" | "Approved" | "Closed" | "Cancelled"; isInterState: boolean; taxableAmount: number; taxAmount: number; totalAmount: number;
  terms: string | null; notes: string | null; lines: PurchaseOrderLine[]; amendmentNo?: number; amendmentPending?: boolean;
};

export type GoodsReceiptLine = { id: string; lineNo: number; itemId: string | null; batchNo: string | null; expiryDate: string | null; purchaseOrderLineId: string; description: string; uom: string; quantity: number; rate: number; amount: number; invoicedQuantity: number; invoicedAmount: number; gstRate: number;
  unitFactor?: number; stockQuantity?: number; serialNos?: string[] };
export type GoodsReceipt = {
  id: string; number: string | null; branchId: string; supplierId: string; supplierName: string; purchaseOrderId: string; purchaseOrderNumber: string | null;
  receiptDate: string; warehouseId: string | null; warehouseCode: string | null; supplierDeliveryNote: string | null; status: "Draft" | "Posted" | "Cancelled"; totalAmount: number; journalId: string | null; notes: string | null;
  createdBy: string | null; createdAt: string; lines: GoodsReceiptLine[];
};

export type MatchStatus = "NotApplicable" | "Matched" | "Exception";
export type SupplierInvoiceLine = {
  id: string; lineNo: number; goodsReceiptLineId: string | null; purchaseOrderLineId: string | null; accountId: string; description: string; quantity: number; rate: number;
  poRate: number | null; taxableAmount: number; gstRate: number; cgst: number; sgst: number; igst: number; clearedAmount: number;
};
export type SupplierInvoice = DocAudit & {
  id: string; number: string | null; branchId: string; supplierId: string; supplierName: string; supplierInvoiceNumber: string; invoiceDate: string; postingDate: string;
  dueDate: string; status: "Draft" | "PendingApproval" | "Posted" | "Cancelled"; matchStatus: MatchStatus; matchNotes: string | null; isInterState: boolean;
  taxableAmount: number; cgst: number; sgst: number; igst: number; totalAmount: number; paidAmount: number; outstanding: number; journalId: string | null;
  notes: string | null; lines: SupplierInvoiceLine[];
  tdsSectionId: string | null; tdsSectionCode: string | null; tdsRate: number; tdsBase: number; tdsAmount: number; tdsNote: string | null;
  tdsWaiverReason: string | null; payableAmount: number; debitNoteAmount: number;
};

export const PAYMENT_MODES = ["BankTransfer", "Cheque", "Upi", "Cash", "Other"] as const;
export type PaymentAllocation = { id: string; supplierInvoiceId: string; invoiceNumber: string | null; supplierInvoiceNumber: string; amount: number };
export type SupplierPayment = DocAudit & {
  id: string; number: string | null; branchId: string; supplierId: string; supplierName: string; paymentDate: string; paidFromAccountId: string; amount: number;
  allocatedAmount: number; mode: (typeof PAYMENT_MODES)[number]; reference: string | null; status: "Draft" | "PendingApproval" | "Posted" | "Cancelled";
  journalId: string | null; notes: string | null; allocations: PaymentAllocation[];
  /** Advance settled later against invoices (active adjustments). */
  adjustedAmount: number;
};
export type AdvanceAdjustment = {
  id: string; supplierId: string; paymentId: string; paymentNumber: string | null; supplierInvoiceId: string; invoiceNumber: string | null; supplierInvoiceNumber: string;
  amount: number; adjustmentDate: string; note: string | null; status: "Active" | "Reversed"; createdBy: string | null; createdAt: string;
  reversedBy: string | null; reversedAt: string | null; reversalReason: string | null;
};
export type OpenAdvance = { paymentId: string; number: string | null; supplierId: string; supplierName: string; paymentDate: string; amount: number; allocated: number; adjusted: number; balance: number };

export type SupplierAgingRow = { supplierId: string; code: string; name: string; notDue: number; days1To30: number; days31To60: number; days61To90: number; over90: number; openInvoices: number; ledgerBalance: number; unallocated: number };
export type SupplierAging = { asOf: string; rows: SupplierAgingRow[]; totalNotDue: number; totalDays1To30: number; totalDays31To60: number; totalDays61To90: number; totalOver90: number; totalOpenInvoices: number; totalLedgerBalance: number; totalUnallocated: number; controlAccountBalance: number; isReconciled: boolean };
export type SupplierLedger = { supplierId: string; code: string; name: string; from: string; to: string; openingBalance: number; entries: (LedgerEntry & { sourceId: string | null })[]; totalDebit: number; totalCredit: number; closingBalance: number };
export type PoVarianceRow = { purchaseOrderId: string; poNumber: string | null; orderDate: string; status: string; supplierName: string; lineNo: number; description: string; uom: string; orderedQuantity: number; receivedQuantity: number; invoicedQuantity: number; poRate: number; receivedValue: number; invoicedValue: number; clearedValue: number; priceVariance: number; pendingReceipt: number; pendingInvoice: number };
export type PoVariance = { from: string; to: string; rows: PoVarianceRow[]; totalPriceVariance: number };
export type GrniRow = { goodsReceiptId: string; grnNumber: string | null; receiptDate: string; supplierName: string; poNumber: string | null; lineNo: number; description: string; uninvoicedQuantity: number; uninvoicedAmount: number; ageDays: number };
export type GrniReport = { asOf: string; rows: GrniRow[]; totalUninvoiced: number; ledgerBalance: number; difference: number };

// ---------------------------------------------------------------- sales
export type Customer = {
  id: string; code: string; name: string; legalName: string | null; gstin: string | null; pan: string | null; stateCode: string | null;
  billingAddress: string | null; shippingAddress: string | null; email: string | null; phone: string | null; paymentTermsDays: number;
  creditLimit: number | null; receivableAccountId: string; salespersonId: string | null; isActive: boolean; createdAt: string;
  gstTreatment: CustomerGstTreatment;
};
export type CustomerCredit = { customerId: string; creditLimit: number | null; ledgerBalance: number; openOrders: number; exposure: number; available: number | null };
export type Salesperson = { id: string; code: string; name: string; email: string | null; phone: string | null; isActive: boolean };

export type SalesLine = {
  id: string; lineNo: number; description: string; hsnCode: string | null; accountId: string; quantity: number; uom: string; rate: number;
  discountPercent: number; discountAmount: number; taxableAmount: number; gstRate: number; cgst: number; sgst: number; igst: number; total: number;
  itemId: string | null; sourceLineId: string | null; deliveryLineId: string | null; deliveredQuantity: number | null; invoicedQuantity: number | null;
  priceIncludesTax: boolean; unitFactor?: number; reservedQuantity?: number; contractLineId?: string | null;
};
type PricedDoc = {
  id: string; number: string | null; branchId: string; customerId: string; customerName: string; salespersonId: string | null; placeOfSupply: string | null;
  isInterState: boolean; discountAmount: number; taxableAmount: number; cgst: number; sgst: number; igst: number; totalAmount: number;
  notes: string | null; createdBy: string | null; createdAt: string; lines: SalesLine[];
};
export type Quotation = PricedDoc & {
  quoteDate: string; validUntil: string | null; isExpired: boolean; status: "Draft" | "Sent" | "Accepted" | "Lost" | "Cancelled";
  terms: string | null; lostReason: string | null; salesOrderId: string | null; salesOrderNumber: string | null;
};
export type SalesOrder = PricedDoc & {
  quotationId: string | null; quotationNumber: string | null; orderDate: string; expectedDeliveryDate: string | null; customerPoNumber: string | null;
  status: "Draft" | "PendingApproval" | "Approved" | "Closed" | "Cancelled"; terms: string | null; creditHoldNote: string | null; rejectionReason: string | null;
  approvedBy: string | null; approvedAt: string | null; fullyDelivered: boolean; fullyInvoiced: boolean;
};
export type DeliveryLine = { id: string; lineNo: number; salesOrderLineId: string; itemId: string | null; batchNo: string | null; costValue: number; description: string; hsnCode: string | null; uom: string; quantity: number; invoicedQuantity: number; rate: number; discountPercent: number; gstRate: number;
  unitFactor?: number; serialNos?: string[] };
export type Delivery = {
  id: string; number: string | null; branchId: string; customerId: string; customerName: string; salesOrderId: string; salesOrderNumber: string | null;
  deliveryDate: string; warehouseId: string | null; warehouseCode: string | null; journalId: string | null; status: "Draft" | "Dispatched" | "Delivered" | "Cancelled"; shippingAddress: string | null; transporter: string | null;
  vehicleNumber: string | null; trackingNumber: string | null; dispatchedAt: string | null; deliveredOn: string | null; receivedBy: string | null;
  notes: string | null; createdBy: string | null; createdAt: string; fullyInvoiced: boolean; lines: DeliveryLine[];
};
export type SalesInvoice = PricedDoc & {
  invoiceDate: string; dueDate: string; customerPoNumber: string | null; billingAddress: string | null; shippingAddress: string | null;
  status: "Draft" | "PendingApproval" | "Posted" | "Cancelled"; amountInWords: string; receivedAmount: number; creditedAmount: number; debitedAmount: number;
  outstanding: number; creditHoldNote: string | null; journalId: string | null; rejectionReason: string | null; approvedBy: string | null; approvedAt: string | null;
  buyerGstin?: string | null; buyerGstTreatment?: CustomerGstTreatment; placeOfSupplyState: string | null;
};
export type ReceiptAllocation = { id: string; salesInvoiceId: string; invoiceNumber: string | null; amount: number };
export type CustomerReceipt = {
  id: string; number: string | null; branchId: string; customerId: string; customerName: string; receiptDate: string; depositAccountId: string; amount: number;
  allocatedAmount: number; mode: (typeof PAYMENT_MODES)[number]; reference: string | null; status: "Draft" | "Posted" | "Cancelled"; journalId: string | null;
  notes: string | null; createdBy: string | null; createdAt: string; allocations: ReceiptAllocation[]; tdsAmount: number; tdsSection: string | null;
};
export const NOTE_REASONS = ["SalesReturn", "PriceAdjustment", "Discount", "Deficiency", "Other"] as const;
export type CustomerNoteLine = { id: string; lineNo: number; salesInvoiceLineId: string; itemId: string | null; costValue: number; accountId: string; description: string; quantity: number; rate: number; taxableAmount: number; gstRate: number; cgst: number; sgst: number; igst: number; serialNos?: string[] };
export type CustomerNote = {
  id: string; number: string | null; kind: "CreditNote" | "DebitNote"; branchId: string; customerId: string; customerName: string; salesInvoiceId: string;
  invoiceNumber: string | null; noteDate: string; warehouseId: string | null; warehouseCode: string | null; reason: (typeof NOTE_REASONS)[number]; reasonText: string | null; status: "Draft" | "PendingApproval" | "Posted" | "Cancelled";
  isInterState: boolean; taxableAmount: number; cgst: number; sgst: number; igst: number; totalAmount: number; amountInWords: string; journalId: string | null;
  notes: string | null; rejectionReason: string | null; createdBy: string | null; createdAt: string; approvedBy: string | null; approvedAt: string | null; lines: CustomerNoteLine[];
};

export type CustomerAgingRow = { customerId: string; code: string; name: string; creditLimit: number | null; notDue: number; days1To30: number; days31To60: number; days61To90: number; over90: number; openInvoices: number; ledgerBalance: number; unapplied: number };
export type CustomerAging = { asOf: string; rows: CustomerAgingRow[]; totalNotDue: number; totalDays1To30: number; totalDays31To60: number; totalDays61To90: number; totalOver90: number; totalOpenInvoices: number; totalLedgerBalance: number; totalUnapplied: number; controlAccountBalance: number; isReconciled: boolean };
export type CustomerLedger = { customerId: string; code: string; name: string; from: string; to: string; openingBalance: number; entries: (LedgerEntry & { sourceId: string | null })[]; totalDebit: number; totalCredit: number; closingBalance: number };
export type SalesRegisterRow = { documentType: "Invoice" | "CreditNote" | "DebitNote"; id: string; number: string | null; date: string; branchId: string; branchName: string; customerId: string; customerName: string; customerGstin: string | null; salespersonId: string | null; salespersonName: string | null; taxableAmount: number; cgst: number; sgst: number; igst: number; totalAmount: number };
export type SalesRegisterGroup = { key: string | null; name: string; documents: number; taxableAmount: number; taxAmount: number; totalAmount: number };
export type SalesRegister = { from: string; to: string; groupBy: string; rows: SalesRegisterRow[]; groups: SalesRegisterGroup[]; totalTaxable: number; totalCgst: number; totalSgst: number; totalIgst: number; totalAmount: number };
export type PendingOrderRow = { salesOrderId: string; orderNumber: string | null; orderDate: string; expectedDeliveryDate: string | null; status: string; customerName: string; lineNo: number; description: string; uom: string; orderedQuantity: number; deliveredQuantity: number; invoicedQuantity: number; pendingDelivery: number; deliveredNotInvoiced: number; pendingDeliveryValue: number; pendingInvoiceValue: number };
export type PendingOrders = { rows: PendingOrderRow[]; totalPendingDeliveryValue: number; totalPendingInvoiceValue: number };

// ---------------------------------------------------------------- inventory
export type Unit = { id: string; code: string; name: string; allowsFraction: boolean; isActive: boolean };
export type ItemCategory = { id: string; code: string; name: string; isActive: boolean };
export type Warehouse = { id: string; branchId: string; branchCode: string; code: string; name: string; address: string | null; isActive: boolean };
export type Item = {
  id: string; code: string; barcode: string | null; name: string; description: string | null; categoryId: string | null; categoryName: string | null;
  unitId: string; unitCode: string; allowsFraction: boolean; type: "Stock" | "Service"; hsnCode: string | null; gstRate: number; salesRate: number | null;
  purchaseRate: number | null; trackBatch: boolean; trackExpiry: boolean; reorderLevel: number; reorderQuantity: number; inventoryAccountId: string | null;
  cogsAccountId: string | null; incomeAccountId: string | null; expenseAccountId: string | null; isActive: boolean; onHand: number; stockValue: number; hasMovements: boolean;
  trackSerial: boolean; alternateUnits: ItemUnit[] | null; inspectionRequired?: boolean; qualityQuantity?: number; blockedQuantity?: number;
};
export type ItemUnit = { unitId: string; unitCode: string; factor: number; allowsFraction: boolean };
export const ADJUSTMENT_KINDS = ["Opening", "Receipt", "Issue", "Count"] as const;
export type StockAdjustmentLine = { id: string; lineNo: number; itemId: string; itemCode: string; itemName: string; unit: string; quantity: number; unitCost: number | null;
  batchNo: string | null; expiryDate: string | null; bookQuantity: number | null; postedQuantity: number; postedValue: number; serialNos?: string[]; fromBlocked?: boolean };
export type StockAdjustment = {
  id: string; number: string | null; kind: (typeof ADJUSTMENT_KINDS)[number]; branchId: string; warehouseId: string; warehouseCode: string; adjustmentDate: string;
  status: "Draft" | "PendingApproval" | "Posted" | "Cancelled"; offsetAccountId: string | null; reason: string; notes: string | null; totalValue: number;
  journalId: string | null; rejectionReason: string | null; createdBy: string | null; createdAt: string; submittedBy: string | null; approvedBy: string | null;
  approvedAt: string | null; lines: StockAdjustmentLine[];
  maintenanceWorkOrderId: string | null; maintenanceWorkOrderNumber: string | null;
};
export type StockTransferLine = { id: string; lineNo: number; itemId: string; itemCode: string; itemName: string; unit: string; quantity: number; batchNo: string | null; postedValue: number;
  serialNos: string[] | null; receivedQuantity: number; receivedValue: number; shortageQuantity: number; shortageValue: number; outstandingQuantity: number; outstandingValue: number; trackSerial: boolean };
export type StockTransferReceipt = { id: string; receiptDate: string; totalValue: number; journalId: string | null; notes: string | null; createdBy: string | null; createdAt: string;
  lines: { transferLineId: string; quantity: number; value: number; serialNos: string[] }[] };
export type StockTransfer = {
  id: string; number: string | null; branchId: string; fromWarehouseId: string; fromWarehouseCode: string; toWarehouseId: string; toWarehouseCode: string;
  transferDate: string; status: "Draft" | "Posted" | "Cancelled" | "InTransit" | "Received"; notes: string | null; totalValue: number; createdBy: string | null; createdAt: string;
  postedBy: string | null; postedAt: string | null; lines: StockTransferLine[];
  mode: "OneStep" | "TwoStep"; toBranchId: string | null; dispatchJournalId: string | null; shortageJournalId: string | null; shortageAccountId: string | null;
  shortageValue: number; shortageReason: string | null; shortageApprovedBy: string | null; shortageApprovedAt: string | null; receipts: StockTransferReceipt[] | null;
};
export type InTransitRow = { transferId: string; number: string | null; transferDate: string; fromWarehouseId: string; fromWarehouseCode: string; toWarehouseId: string; toWarehouseCode: string;
  itemId: string; itemCode: string; itemName: string; unit: string; dispatched: number; received: number; shortage: number; outstanding: number; outstandingValue: number; daysInTransit: number };
export type InTransitReport = { asOf: string; rows: InTransitRow[]; totalValue: number; ledgerBalance: number | null; reconciled: boolean | null };
export type SerialStatus = "InStock" | "InTransit" | "Out";
export type SerialNumber = { id: string; itemId: string; itemCode: string; itemName: string; serialNo: string; status: SerialStatus; warehouseId: string | null; warehouseCode: string | null; updatedAt: string };
export type SerialMovement = { movementId: string; sequence: number; date: string; warehouseId: string; warehouseCode: string; sourceType: string; sourceId: string;
  sourceNumber: string | null; direction: string; isReversal: boolean };
export type SerialHistory = { serial: SerialNumber; movements: SerialMovement[]; note: string | null };
export const LANDED_COST_KINDS = ["Freight", "Duty", "Insurance", "Other"] as const;
export type LandedCostAllocation = { goodsReceiptLineId: string; goodsReceiptId: string; goodsReceiptNumber: string | null; itemId: string; itemCode: string; itemName: string; unit: string;
  warehouseId: string; warehouseCode: string; receivedQuantity: number; basisAmount: number; amount: number; onHandQuantity: number; capitalisedAmount: number; expensedAmount: number };
export type LandedCost = {
  id: string; number: string | null; branchId: string; voucherDate: string; status: "Draft" | "Posted" | "Cancelled"; basis: "Value" | "Quantity"; chargeAccountId: string;
  chargeAccountName: string; supplierInvoiceId: string | null; supplierInvoiceNumber: string | null; notes: string | null; totalAmount: number; capitalisedAmount: number;
  expensedAmount: number; journalId: string | null; createdBy: string | null; createdAt: string; postedBy: string | null; postedAt: string | null; cancelReason: string | null;
  charges: { id: string; lineNo: number; kind: (typeof LANDED_COST_KINDS)[number]; description: string; amount: number }[];
  receipts: { goodsReceiptId: string; number: string | null; receiptDate: string; supplierName: string; totalAmount: number }[];
  allocations: LandedCostAllocation[]; allocationsArePreview: boolean;
};
export type StockSummaryRow = { itemId: string; itemCode: string; itemName: string; category: string | null; unit: string; warehouseId: string; warehouseCode: string; quantity: number; value: number; averageCost: number };
export type InventoryReconciliationRow = { accountId: string; accountCode: string; accountName: string; stockValue: number; ledgerBalance: number; difference: number };
export type StockSummary = { asOf: string; rows: StockSummaryRow[]; totalQuantity: number; totalValue: number; reconciliation: InventoryReconciliationRow[] | null; reconciled: boolean };
export type MovementRow = { id: string; sequence: number; date: string; warehouseId: string; warehouseCode: string; sourceType: string; sourceId: string; sourceNumber: string | null;
  batchNo: string | null; inQuantity: number; outQuantity: number; unitCost: number; value: number; balanceQuantity: number; balanceValue: number; isReversal: boolean };
export type MovementLedger = { itemId: string; itemCode: string; itemName: string; unit: string; warehouseId: string | null; from: string; to: string; openingQuantity: number;
  openingValue: number; rows: MovementRow[]; inQuantity: number; outQuantity: number; closingQuantity: number; closingValue: number };
export type AvailabilityRow = { itemId: string; itemCode: string; itemName: string; unit: string; onHand: number; reserved: number; available: number; onOrder: number;
  reorderLevel: number; reorderQuantity: number; belowReorder: boolean; warehouses: { warehouseId: string; warehouseCode: string; quantity: number }[];
  qualityQuantity: number; blockedQuantity: number };
export type SlowMovingRow = { itemId: string; itemCode: string; itemName: string; unit: string; onHand: number; value: number; lastIssueDate: string | null;
  daysSinceLastIssue: number | null; issuedInWindow: number; class: "NonMoving" | "SlowMoving" | "Moving" };
export type SlowMovingReport = { asOf: string; days: number; rows: SlowMovingRow[]; nonMovingValue: number; slowMovingValue: number };
export type BatchExpiryRow = { itemId: string; itemCode: string; itemName: string; unit: string; warehouseId: string; warehouseCode: string; batchNo: string; expiryDate: string;
  quantity: number; daysToExpiry: number; expired: boolean };

// ---------------------------------------------------------------- tax
export const SUPPLIER_GST_TREATMENTS = ["Registered", "Unregistered", "Composition", "Overseas"] as const;
export type SupplierGstTreatment = (typeof SUPPLIER_GST_TREATMENTS)[number];
export const CUSTOMER_GST_TREATMENTS = ["Registered", "Unregistered", "Sez", "Overseas"] as const;
export type CustomerGstTreatment = (typeof CUSTOMER_GST_TREATMENTS)[number];
export type DeducteeType = "IndividualOrHuf" | "Other";
export type TdsThresholdMode = "FullAmountOnceExceeded" | "ExcessOverThreshold";

export type TaxSettings = { enforceGstRates: boolean; minHsnDigits: number; b2clThreshold: number | null; lutNumber: string | null; lutValidFrom: string | null; lutValidTo: string | null; tdsRoundToRupee: boolean };
export type GstRateSlab = { id: string; rate: number; description: string | null; effectiveFrom: string; effectiveTo: string | null };
export type TdsRate = { id?: string; effectiveFrom: string; effectiveTo: string | null; rateIndividual: number; rateOther: number; rateNoPan: number; singleThreshold: number | null; aggregateThreshold: number | null };
export type TdsSection = { id: string; code: string; name: string; thresholdMode: TdsThresholdMode; payableAccountId: string | null; isActive: boolean; rates: TdsRate[] };

export type TdsChallanLine = { id: string; lineNo: number; tdsSectionId: string; sectionCode: string; amount: number };
export type TdsChallan = DocAudit & {
  id: string; number: string | null; branchId: string; challanDate: string; paidFromAccountId: string; periodMonth: string; bsrCode: string | null; challanSerial: string | null;
  amount: number; status: "Draft" | "PendingApproval" | "Posted" | "Cancelled"; journalId: string | null; notes: string | null; lines: TdsChallanLine[];
};
export type TdsPendingRow = { tdsSectionId: string; code: string; name: string; deducted: number; deposited: number; pending: number };

export type TaxTotals = { key: string; documents: number; taxableAmount: number; cgst: number; sgst: number; igst: number; tax: number };
export type OutwardRow = { section: string; documentType: string; documentId: string; number: string | null; date: string; customerName: string; gstin: string | null; placeOfSupply: string | null; originalNumber: string | null; gstRate: number; taxableAmount: number; cgst: number; sgst: number; igst: number; totalAmount: number };
export type OutwardRegister = { from: string; to: string; b2clThreshold: number | null; rows: OutwardRow[]; sections: TaxTotals[]; total: TaxTotals; warnings: string[] };
export type HsnRow = { hsnCode: string; uom: string; gstRate: number; quantity: number; taxableAmount: number; cgst: number; sgst: number; igst: number };
export type HsnSummary = { from: string; to: string; rows: HsnRow[]; total: TaxTotals; linesWithoutHsn: number };
export type InwardRow = { section: string; documentType: string; documentId: string; number: string | null; supplierInvoiceNumber: string; invoiceDate: string; postingDate: string; supplierName: string; gstin: string | null; gstRate: number; taxableAmount: number; cgst: number; sgst: number; igst: number; totalAmount: number };
export type InwardRegister = { from: string; to: string; rows: InwardRow[]; sections: TaxTotals[]; total: TaxTotals };
export type GstComponent = { component: string; register: number; ledger: number; difference: number };
export type GstSummary = { from: string; to: string; output: GstComponent[]; input: GstComponent[]; netCgst: number; netSgst: number; netIgst: number; isReconciled: boolean };
export type TdsDeductionRow = { documentType: string; documentId: string; number: string | null; supplierInvoiceNumber: string; date: string; supplierName: string; pan: string | null; deducteeType: DeducteeType; sectionCode: string; base: number; rate: number; amount: number };
export type TdsDepositRow = { documentType: string; challanId: string; number: string | null; date: string; periodMonth: string; bsrCode: string | null; challanSerial: string | null; sectionCode: string; amount: number };
export type TdsRegister = { from: string; to: string; deductions: TdsDeductionRow[]; deposits: TdsDepositRow[]; sections: { sectionCode: string; deducted: number; deposited: number }[]; totalDeducted: number; totalDeposited: number; outstandingAsOfTo: number; ledgerBalance: number; isReconciled: boolean };
export type TdsReceivableRow = { documentType: string; receiptId: string; number: string | null; date: string; customerName: string; customerPan: string | null; section: string | null; amount: number };
export type TdsReceivableRegister = { from: string; to: string; rows: TdsReceivableRow[]; total: number; outstandingAsOfTo: number; ledgerBalance: number; isReconciled: boolean };

export type EInvoiceState = { invoiceId: string; eInvoiceStatus: "None" | "Active" | "Cancelled"; irn: string | null; irnAckNumber: string | null; irnAckDate: string | null; signedQrCode: string | null;
  irnCancelledAt: string | null; ewayBillStatus: "None" | "Active" | "Cancelled"; ewayBillNumber: string | null; ewayBillDate: string | null; ewayBillValidUntil: string | null };
export type EInvoiceReadiness = { invoiceId: string; ready: boolean; issues: string[]; provider: string; providerConfigured: boolean; eInvoiceStatus: string; ewayBillStatus: string };
export type GstPortalLog = { id: string; at: string; operation: "GenerateIrn" | "CancelIrn" | "GenerateEwayBill" | "CancelEwayBill"; outcome: "Succeeded" | "Rejected" | "Failed" | "NotConfigured";
  provider: string; reference: string | null; errorCode: string | null; message: string | null; durationMs: number; by: string | null };

export type AccountBalance = { accountId: string; code: string; name: string; balance: number };
export type PartyTotal = { id: string; name: string; amount: number };
export type AgingSummary = { asOf: string; notDue: number; overdue: number; over90: number; openDocuments: number };
export type ManufacturingOverviewSection = {
  draftOrders: number; releasedOrders: number; inProgressOrders: number; onHoldOrders: number; completedInPeriod: number;
  goodQuantity: number; scrapQuantity: number; yieldPercent: number | null; downtimeMinutes: number; averageOeePercent: number | null; openWipCost: number;
};
export type QualityOverviewSection = {
  openLots: number; lotsDecided: number; acceptancePercent: number | null; openNcrs: number; overdueCapaActions: number;
  gaugesDue: number; qualityHeldStock: number; blockedStock: number;
};
export type MaintenanceOverviewSection = {
  openWorkOrders: number; overdueWorkOrders: number; plansDue: number; breakdownsInPeriod: number;
  downtimeHoursInPeriod: number; preventiveSharePercent: number | null;
};
export type ExecutiveDashboard = {
  from: string; to: string; branchId: string | null; previousFrom: string; previousTo: string;
  finance: {
    cashAndBank: AccountBalance[]; cashAndBankTotal: number; receivables: number; payables: number; income: number; expenses: number; netProfit: number;
    previousIncome: number; previousExpenses: number; previousNetProfit: number; trend: { month: string; income: number; expenses: number }[]; topExpenses: StatementLine[];
    draftJournals: number; recentJournals: Dashboard["recent"];
  } | null;
  sales: { invoices: number; notes: number; netSales: number; taxAmount: number; totalAmount: number; previousNetSales: number; topCustomers: PartyTotal[]; receivables: AgingSummary | null } | null;
  purchases: { bills: number; netPurchases: number; taxAmount: number; totalAmount: number; previousNetPurchases: number; topSuppliers: PartyTotal[]; payables: AgingSummary | null } | null;
  trade: { month: string; sales: number | null; purchases: number | null }[] | null;
  inventory: { asOf: string; stockValue: number; itemsInStock: number; belowReorder: number; lowStock: { itemId: string; code: string; name: string; onHand: number; reorderLevel: number; reorderQuantity: number }[] } | null;
  tax: { asOf: string; outputGst: number; inputGst: number; netGst: number; tdsPayable: number; tdsReceivable: number } | null;
  budget: { financialYearId: string; financialYear: string; from: string; to: string; basis: string; incomeBudget: number; incomeActual: number; expenseBudget: number; expenseActual: number; netBudget: number; netActual: number } | null;
  approvals: { kind: string; label: string; count: number }[];
  branches: { branchId: string; code: string; name: string; income: number; expenses: number; netProfit: number; netSales: number | null }[] | null;
  notes: string[];
  manufacturing?: ManufacturingOverviewSection | null;
  quality?: QualityOverviewSection | null;
  maintenance?: MaintenanceOverviewSection | null;
  generatedAtUtc?: string;
};

export type BudgetStatus = "Draft" | "PendingApproval" | "Approved" | "Superseded";
export type BudgetSummary = {
  id: string; financialYearId: string; financialYear: string; branchId: string | null; branchName: string | null; name: string; revision: number;
  supersedesId: string | null; status: BudgetStatus; income: number; expenses: number; net: number; createdAt: string; createdBy: string | null;
  submittedBy: string | null; approvedBy: string | null; approvedAt: string | null; rejectionReason: string | null;
};
export type BudgetRow = { accountId: string; code: string; name: string; type: AccountType; months: number[]; total: number };
export type BudgetView = { summary: BudgetSummary; notes: string | null; months: string[]; rows: BudgetRow[] };
export type BudgetVarianceRow = { accountId: string; code: string; name: string; type: AccountType; budget: number; actual: number; variance: number; variancePercent: number | null; favourable: boolean };
export type BudgetVsActual = {
  financialYearId: string; financialYear: string; from: string; to: string; branchId: string | null; budgets: { id: string; name: string; revision: number; branchId: string | null }[];
  basis: string; rows: BudgetVarianceRow[]; months: { month: string; incomeBudget: number; incomeActual: number; expenseBudget: number; expenseActual: number }[];
  incomeBudget: number; incomeActual: number; expenseBudget: number; expenseActual: number; netBudget: number; netActual: number;
};

export type CashFlowCategory = "Operating" | "Investing" | "Financing";
export type CashFlowLine = { accountId: string; code: string; name: string; category: CashFlowCategory; defaultRule: boolean; amount: number };
export type CashFlowStatement = {
  from: string; to: string; branchId: string | null; netProfit: number;
  operating: CashFlowLine[]; operatingTotal: number; investing: CashFlowLine[]; investingTotal: number; financing: CashFlowLine[]; financingTotal: number;
  netChange: number; openingCash: number; closingCash: number; reconciles: boolean;
  cashAccounts: { accountId: string; code: string; name: string; opening: number; closing: number }[];
  direct: { sourceType: string; label: string; receipts: number; payments: number; journals: number }[]; directReceipts: number; directPayments: number; basis: string;
};

export type YearEndStatus = "PendingApproval" | "Posted" | "Rejected" | "Reversed";
export type YearEndPreview = {
  financialYearId: string; financialYear: string; closingDate: string; yearStatus: string; closingPeriodOpen: boolean;
  retainedEarningsAccountId: string | null; retainedEarningsAccount: string | null;
  accounts: { accountId: string; code: string; name: string; type: AccountType; balance: number }[];
  branches: { branchId: string; code: string; name: string; netProfit: number; ledgers: number }[];
  totalIncome: number; totalExpenses: number; netProfit: number; pendingJournals: number; pendingClosingId: string | null; blockers: string[];
};
export type YearEndClosing = {
  id: string; financialYearId: string; financialYear: string; closingDate: string; status: YearEndStatus; amount: number;
  retainedEarningsAccountId: string; retainedEarningsAccount: string; createdBy: string | null; createdByName: string | null; createdAt: string;
  approvedBy: string | null; approvedByName: string | null; approvedAt: string | null; postedAt: string | null;
  rejectionReason: string | null; reversalReason: string | null; reversedAt: string | null;
  journals: { id: string; number: string | null; branchId: string; branchName: string; status: JournalStatus; amount: number }[];
};

export type BankAccountSummary = {
  id: string; code: string; name: string; isActive: boolean; bookBalance: number; statementBalance: number | null;
  statementsFrom: string | null; statementsTo: string | null; statements: number; unmatchedStatementLines: number; unmatchedBookLines: number;
};
export type StatementMapping = {
  dateColumn: number; descriptionColumn: number; referenceColumn: number | null; withdrawalColumn: number | null; depositColumn: number | null;
  amountColumn: number | null; balanceColumn: number | null; dateFormat: string; hasHeader: boolean; skipRows: number;
};
export type ParsedStatementLine = { row: number; date: string; description: string; reference: string | null; amount: number; balance: number | null };
export type StatementPreview = {
  sample: string[][]; totalRows: number; lines: ParsedStatementLine[]; lineCount: number; from: string | null; to: string | null;
  openingBalance: number | null; closingBalance: number | null; deposits: number; withdrawals: number; previousClosing: number | null; previousTo: string | null;
  errors: string[]; skippedRows: number; reversed: boolean; dateFormats: string[];
};
export type StatementSummary = {
  id: string; bankAccountId: string; fromDate: string; toDate: string; openingBalance: number; closingBalance: number; fileName: string | null;
  lines: number; matchedLines: number; createdAt: string; createdByName: string | null; canDelete: boolean;
};
export type StatementLineView = { id: string; statementId: string; lineNo: number; date: string; description: string; reference: string | null; amount: number; balance: number | null; matchId: string | null };
export type BookLineView = { journalLineId: string; journalId: string; number: string | null; date: string; narration: string; description: string | null; reference: string | null;
  branchCode: string; sourceType: string; amount: number; matchId: string | null };
export type BankMatchView = { id: string; amount: number; suggested: boolean; createdAt: string; createdByName: string | null; statementLines: StatementLineView[]; bookLines: BookLineView[] };
export type ReconciliationWorkspace = { bankAccountId: string; from: string; to: string; statementLines: StatementLineView[]; bookLines: BookLineView[]; matches: BankMatchView[] };
export type MatchSuggestion = { statementLineId: string; journalLineId: string; score: number; reason: string };
export type ReconItem = { date: string; description: string; reference: string | null; amount: number; journalId: string | null; statementLineId: string | null };
export type BankReconciliationStatement = {
  bankAccountId: string; code: string; name: string; asOf: string; reconciliationStart: string | null; statementsTo: string | null; bookBalance: number;
  depositsNotCredited: ReconItem[]; paymentsNotPresented: ReconItem[]; bankCreditsNotInBooks: ReconItem[]; bankDebitsNotInBooks: ReconItem[];
  openingDifference: number; calculatedBankBalance: number; statementBalance: number | null; difference: number | null; basis: string;
};
export type BankingProviderStatus = { name: string; isConfigured: boolean; message: string };

// Notifications (Phase 7)
export type NotificationKind = "ApprovalRequest" | "Decision" | "Exception";
export interface AppNotification {
  id: string; kind: NotificationKind; event: string; title: string; body: string | null; link: string | null;
  createdAt: string; readAt: string | null; resolvedAt: string | null;
}
export interface NotificationList { page: Paged<AppNotification>; unread: number }
export interface NotificationSummary { unread: number; openRequests: number; latest: AppNotification[] }
export interface NotificationSettings {
  emailEnabled: boolean; email: string; channel: { configured: boolean; provider: string };
  outbox: { pending: number; sent: number; failed: number; lastError: string | null } | null;
}

export type AttachmentEntityType =
  | "Journal" | "PurchaseRequisition" | "SupplierQuotation" | "PurchaseOrder" | "GoodsReceipt" | "SupplierInvoice" | "SupplierPayment" | "SupplierDebitNote"
  | "Quotation" | "SalesOrder" | "Delivery" | "SalesInvoice" | "CustomerNote" | "CustomerReceipt" | "CustomerRefund" | "ContraVoucher"
  | "StockAdjustment" | "LandedCostVoucher" | "ProductionOrder" | "TdsChallan" | "FixedAsset";

export type Attachment = {
  id: string; entityType: AttachmentEntityType; entityId: string; fileName: string; contentType: string; sizeBytes: number; sha256: string;
  description: string | null; uploadedBy: string; uploadedByName: string | null; uploadedAt: string;
  removedBy: string | null; removedByName: string | null; removedAt: string | null; removalReason: string | null;
};

export type AttachmentList = { items: Attachment[]; canAttach: boolean; storageConfigured: boolean; maxBytes: number; allowedExtensions: string[] };
export type UserSession = {
  id: string; client: "web" | "mobile"; deviceName: string; platform: string | null; appVersion: string | null;
  createdAt: string; lastSeenAt: string; lastIp: string | null; expiresAt: string; current: boolean;
};

export interface CashBookEntry {
  journalId: string; number: string | null; narration: string; particulars: string; sourceType: string; sourceId: string | null;
  receipt: number; payment: number; balance: number;
}
export interface CashBookDay { date: string; opening: number; receipts: number; payments: number; closing: number; entries: CashBookEntry[] }
export interface CashBook {
  accountId: string; code: string; name: string; subtype: string; from: string; to: string; openingBalance: number;
  days: CashBookDay[]; totalReceipts: number; totalPayments: number; closingBalance: number; negativeDays: string[];
}

export type PaymentProposalStatus = "Draft" | "PendingApproval" | "Approved" | "Executed" | "Cancelled";
export interface DueBill {
  supplierInvoiceId: string; number: string | null; supplierInvoiceNumber: string; supplierId: string; supplierCode: string; supplierName: string;
  invoiceDate: string; dueDate: string; daysOverdue: number; payableAmount: number; outstanding: number; inProposal: string | null;
}
export interface ProposalLine {
  id: string; supplierId: string; supplierName: string; supplierInvoiceId: string; invoiceNumber: string | null; supplierInvoiceNumber: string;
  dueDate: string; amount: number; outstanding: number; paymentId: string | null; paymentNumber: string | null;
}
export interface PaymentProposal {
  id: string; number: string | null; branchId: string; proposalDate: string; paymentDate: string; dueOnOrBefore: string; paidFromAccountId: string;
  paidFromName: string; mode: (typeof PAYMENT_MODES)[number]; status: PaymentProposalStatus; total: number; bills: number; notes: string | null;
  rejectionReason: string | null; createdBy: string | null; createdAt: string; submittedBy: string | null; approvedBy: string | null; approvedAt: string | null;
  executedAt: string | null; cancelReason: string | null;
  suppliers: { supplierId: string; supplierName: string; bills: number; amount: number }[];
  lines: ProposalLine[];
}

export interface DunningCandidate {
  customerId: string; customerCode: string; customerName: string; email: string | null; phone: string | null; invoices: number; overdue: number;
  oldestDaysOverdue: number; lastLevel: number | null; lastNoticeDate: string | null; nextLevel: number; blocked: string | null; promiseDate: string | null;
}
export interface DunningNotice {
  id: string; number: string; branchId: string; customerId: string; customerName: string; customerAddress: string | null; customerEmail: string | null;
  noticeDate: string; level: number; totalOverdue: number; outstandingNow: number; status: "Issued" | "Cancelled"; createdAt: string; createdBy: string | null;
  cancelledAt: string | null; cancelReason: string | null;
  lines: { salesInvoiceId: string; invoiceNumber: string; invoiceDate: string; dueDate: string; daysOverdue: number; outstanding: number; outstandingNow: number }[];
}
export interface CollectionNote {
  id: string; noteDate: string; kind: "Call" | "Email" | "Visit" | "Promise" | "Dispute" | "Other"; note: string; salesInvoiceId: string | null;
  invoiceNumber: string | null; promiseDate: string | null; promiseAmount: number | null; promiseBroken: boolean; createdBy: string | null; createdAt: string;
}
export interface CustomerCollection {
  customerId: string; code: string; name: string; email: string | null; phone: string | null; asOf: string; overdue: number;
  overdueInvoices: { salesInvoiceId: string; number: string | null; invoiceDate: string; dueDate: string; daysOverdue: number; outstanding: number }[];
  notices: DunningNotice[]; notes: CollectionNote[];
}
export const DUNNING_LEVEL_LABEL: Record<number, string> = { 1: "Friendly reminder", 2: "Second reminder", 3: "Final notice" };

export interface PoAmendment {
  id: string; purchaseOrderId: string; amendmentNo: number; reason: string; status: "PendingApproval" | "Applied" | "Rejected" | "Withdrawn";
  oldTotal: number; newTotal: number; oldExpectedDate: string | null; newExpectedDate: string | null; oldTerms: string | null; newTerms: string | null;
  createdBy: string | null; createdAt: string; decidedBy: string | null; decidedAt: string | null; rejectionReason: string | null;
  lines: { id: string; purchaseOrderLineId: string | null; lineNo: number; description: string; uom: string; gstRate: number; oldQuantity: number;
    newQuantity: number; oldRate: number; newRate: number; isNew: boolean }[];
}

export interface PickList {
  id: string; number: string; deliveryId: string; warehouseId: string; warehouseCode: string; status: "Open" | "Picked" | "Cancelled"; createdAt: string;
  createdBy: string | null; pickedAt: string | null; pickedBy: string | null; cancelledAt: string | null; cancelReason: string | null;
  lines: { id: string; lineNo: number; deliveryLineId: string; itemId: string; itemCode: string; description: string; uom: string; binId: string | null;
    binCode: string | null; batchNo: string | null; requiredQuantity: number; pickedQuantity: number }[];
}
export interface DeliveryPackage {
  id: string; packageNo: number; packageType: string; grossWeightKg: number; netWeightKg: number | null; dimensions: string | null; marks: string | null;
  lines: { deliveryLineId: string; lineNo: number; description: string; uom: string; quantity: number }[];
}
export interface DeliveryPacking {
  deliveryId: string; deliveryNumber: string | null; deliveryStatus: string; customerName: string; pickList: PickList | null; cancelledPickLists: PickList[];
  packages: DeliveryPackage[]; totalGrossWeightKg: number; readyToDispatch: boolean; blocker: string | null;
  lines: { deliveryLineId: string; lineNo: number; description: string; uom: string; quantity: number; isStock: boolean; pickedQuantity: number | null; packedQuantity: number }[];
}

export interface MarginRow {
  key: string; code: string; name: string; quantity: number; revenue: number; cost: number; margin: number; marginPercent: number | null;
  uncostedRevenue: number; lines: number;
}
export interface MarginReport {
  from: string; to: string; branchId: string | null; groupBy: "Item" | "Customer" | "Invoice"; rows: MarginRow[]; revenue: number; cost: number; margin: number;
  marginPercent: number | null; uncostedRevenue: number; creditNoteRevenue: number; returnedCost: number;
}
export interface FinancialRatio {
  key: string; group: "Liquidity" | "Leverage" | "Profitability" | "Efficiency"; name: string; value: number | null; unit: "x" | "%" | "days";
  formula: string; numerator: number; denominator: number; note: string | null;
}
export interface FinancialRatios {
  from: string; to: string; branchId: string | null; ratios: FinancialRatio[];
  basis: { currentAssets: number; cashAndBank: number; inventory: number; receivables: number; currentLiabilities: number; payables: number; debt: number;
    equity: number; totalAssets: number; revenue: number; costOfGoodsSold: number; netProfit: number; creditPurchases: number; periodDays: number };
}

export interface AutoReversalRow { journalId: string; number: string | null; branchId: string; journalDate: string; autoReverseOn: string; narration: string; amount: number; due: boolean }
export interface AutoReversalRun {
  asOf: string;
  reversed: { journalId: string; number: string | null; reversalId: string; reversalNumber: string | null; reversalDate: string }[];
  failed: { journalId: string; number: string | null; autoReverseOn: string; code: string; message: string }[];
}

export type AssetVerificationStatus = "Open" | "Completed" | "Cancelled";
export type AssetVerificationResult = "Pending" | "Found" | "NotFound";
export type AssetCondition = "Good" | "Damaged" | "Idle" | "Obsolete";
export interface AssetVerificationLine {
  id: string; lineNo: number; assetId: string; assetCode: string; assetName: string; serialNumber: string | null; expectedLocation: string | null;
  expectedCustodianName: string | null; netBookValue: number; result: AssetVerificationResult; condition: AssetCondition | null; foundLocation: string | null;
  remarks: string | null; checkedAt: string | null; locationMismatch: boolean;
}
export interface AssetVerification {
  id: string; number: string; branchId: string; branchName: string; verificationDate: string; location: string | null; notes: string | null;
  status: AssetVerificationStatus; createdAt: string; completedAt: string | null; cancelledAt: string | null; cancelReason: string | null;
  summary: { total: number; pending: number; found: number; notFound: number; notGood: number; locationMismatch: number; notFoundNetBookValue: number };
  lines: AssetVerificationLine[];
}
export interface AssetVerificationRow {
  id: string; number: string; branchId: string; branchName: string; verificationDate: string; location: string | null; status: AssetVerificationStatus;
  total: number; pending: number; notFound: number;
}

export type StatementMatch = "Matched" | "AmountDifference" | "OnlyInStatement";
export interface VendorStatementLine {
  id: string; lineNo: number; date: string; reference: string | null; description: string | null; debit: number; credit: number; match: StatementMatch;
  journalLineId: string | null; journalNumber: string | null; ledgerDate: string | null; ledgerAmount: number | null; difference: number; manualMatch: boolean;
}
export interface VendorLedgerEntry { journalLineId: string; journalId: string; journalNumber: string | null; date: string; narration: string; documentNumber: string | null; debit: number; credit: number }
export interface VendorReconciliation {
  id: string; number: string; supplierId: string; supplierCode: string; supplierName: string; fromDate: string; toDate: string;
  status: "Open" | "Completed" | "Cancelled"; notes: string | null; statementBalance: number; ledgerOpening: number; ledgerClosing: number; difference: number;
  onlyInStatement: number; onlyInLedger: number; amountDifferences: number; unexplained: number; lines: VendorStatementLine[]; unmatchedLedger: VendorLedgerEntry[];
}
export interface VendorReconciliationRow { id: string; number: string; supplierId: string; supplierName: string; fromDate: string; toDate: string; status: string; statementBalance: number }

// P2.14 account (open-item) reconciliation
export type GlOpenItem = { journalLineId: string; journalId: string; journalNumber: string | null; date: string; narration: string; reference: string | null;
  description: string | null; debit: number; credit: number; ageDays: number; partyType: string | null; partyId: string | null };
export type GlOpenItemsReport = { accountId: string; accountCode: string; accountName: string; asOf: string; balance: number; openDebit: number; openCredit: number;
  clearedCount: number; ageing: { label: string; amount: number; count: number }[]; items: GlOpenItem[]; truncated: boolean };
export type GlClearingSuggestion = { basis: "Reference" | "Amount"; label: string; amount: number; journalLineIds: string[] };
export type GlClearing = { id: string; number: string; accountId: string; accountCode: string; accountName: string; clearingDate: string; status: "Active" | "Reversed";
  amount: number; notes: string | null; createdAt: string; reversedAt: string | null; reversalReason: string | null;
  lines: { journalLineId: string; journalId: string; journalNumber: string | null; date: string; narration: string; reference: string | null; debit: number; credit: number }[] };

// P2.15 requests for quotation
export type RfqStatus = "Draft" | "Issued" | "Awarded" | "Cancelled";
export type RfqSupplierRow = { supplierId: string; code: string; name: string; address: string | null; gstin: string | null; email: string | null; phone: string | null;
  technicalScore: number | null; evaluationNotes: string | null; declined: boolean };
export type Rfq = { id: string; number: string | null; branchId: string; requisitionId: string; requisitionNumber: string | null; requiredBy: string | null;
  rfqDate: string; responseDueDate: string; status: RfqStatus; technicalWeight: number; minimumTechnicalScore: number; terms: string | null; notes: string | null;
  issuedAt: string | null; awardedQuotationId: string | null; awardedAt: string | null; awardReason: string | null; cancelReason: string | null; createdAt: string;
  lines: { lineNo: number; description: string; quantity: number; uom: string }[]; suppliers: RfqSupplierRow[] };
export type RfqStanding = "Declined" | "NoResponse" | "Partial" | "Expired" | "PendingTechnical" | "Disqualified" | "Ranked";
export type RfqEvaluationRow = { supplierId: string; supplierName: string; standing: RfqStanding; quotationId: string | null; quotationNumber: string | null;
  quotationDate: string | null; late: boolean; validUntil: string | null; taxableAmount: number | null; totalAmount: number | null; coversAllLines: boolean;
  maxDeliveryDays: number | null; technicalScore: number | null; commercialScore: number | null; weightedScore: number | null; rank: number | null; evaluationNotes: string | null };
export type RfqEvaluation = { rfqId: string; status: RfqStatus; technicalWeight: number; minimumTechnicalScore: number; asOf: string; bestSupplierId: string | null;
  rows: RfqEvaluationRow[] };

// Approval inbox (GET approvals): documents waiting for the caller's decision.
export type ApprovalItem = {
  kind: string; kindLabel: string; id: string; reference: string; date: string; title: string; subtitle: string | null; amount: number | null;
  status: string; branchCode: string | null; createdByName: string | null; createdAt: string; createdByMe: boolean; attachmentType: string | null;
  /** The step of its approval chain it waits for; null when it takes the ordinary approval. */
  step: ApprovalStep | null;
  /** The document whose page shows this one (an amendment: its purchase order). */
  pageId: string | null;
};
export type ApprovalStep = { chain: string; number: number; of: number; label: string; roleName: string; yourTurn: boolean };
export type ApprovalDetail = { item: ApprovalItem; fields: { label: string; value: string }[]; lines: { description: string; detail: string | null; amount: number | null }[] };
export type ApprovalInbox = { items: ApprovalItem[]; webOnly: { kind: string; label: string; count: number }[]; truncated: boolean };

// My Tasks (GET my-tasks).
export type UserTaskPriority = "Low" | "Normal" | "High";
export type UserTask = {
  id: string; title: string; notes: string | null; assignedToUserId: string; assignedToName: string; createdBy: string | null; createdByName: string | null;
  dueDate: string | null; priority: UserTaskPriority; status: "Open" | "Done" | "Cancelled"; link: string | null; createdAt: string; completedAt: string | null;
  cancelReason: string | null; overdue: boolean; canEdit: boolean; canComplete: boolean; canCancel: boolean;
};
export type MyTicket = { id: string; number: string; subject: string; priority: string; status: string; openedOn: string; dueOn: string | null; overdue: boolean };
export type MyTaskList = { summary: { open: number; overdue: number; dueToday: number }; tasks: UserTask[]; tickets: MyTicket[] | null };
export type TaskAssignee = { userId: string; name: string };
