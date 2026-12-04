export type UserInfo = { id: string; email: string; fullName: string; isSystemAdmin: boolean };
export type Membership = { id: string; code: string; name: string; permissions: string[]; allBranches: boolean };
export type Me = { user: UserInfo; companies: Membership[] };

export type Company = {
  id: string; code: string; name: string; legalName?: string | null; gstin?: string | null; pan?: string | null;
  stateCode?: string | null; address?: string | null; baseCurrency: string; financialYearStartMonth: number;
  requireJournalApproval: boolean; requirePurchaseApproval: boolean; requirePaymentApproval: boolean; requireSalesOrderApproval: boolean; purchasePriceTolerancePercent: number; isActive: boolean;
};
export type Branch = { id: string; code: string; name: string; gstin?: string | null; stateCode?: string | null; address?: string | null; isHeadOffice: boolean; isActive: boolean };
export type Department = { id: string; code: string; name: string; isActive: boolean };
export type CostCentre = { id: string; code: string; name: string; isProfitCentre: boolean; isActive: boolean };
export type Period = { id: string; name: string; startDate: string; endDate: string; status: "Open" | "Closed" };
export type FinancialYear = { id: string; code: string; startDate: string; endDate: string; status: "Open" | "Closed"; periods: Period[] };

export const ACCOUNT_TYPES = ["Asset", "Liability", "Equity", "Income", "Expense"] as const;
export type AccountType = (typeof ACCOUNT_TYPES)[number];
export const ACCOUNT_SUBTYPES = ["None", "Cash", "Bank", "Receivable", "Payable", "Inventory", "TaxInput", "TaxOutput", "RetainedEarnings", "OpeningBalance",
  "InputCgst", "InputSgst", "InputIgst", "OutputCgst", "OutputSgst", "OutputIgst", "GrniClearing", "PurchasePriceVariance"] as const;
export type Account = {
  id: string; code: string; name: string; type: AccountType; subtype: string; parentId: string | null;
  isGroup: boolean; isSystem: boolean; isActive: boolean; description?: string | null;
};

export type JournalStatus = "Draft" | "PendingApproval" | "Posted" | "Reversed" | "Cancelled";
export type JournalType = "Manual" | "Opening" | "Reversal" | "System";
export type JournalLine = { id: string; lineNo: number; accountId: string; accountCode: string; accountName: string; costCentreId: string | null; debit: number; credit: number; description: string | null;
  partyType?: "Supplier" | "Customer" | null; partyId?: string | null; partyName?: string | null };
export type Journal = {
  id: string; number: string | null; branchId: string; branchCode: string; journalDate: string; type: JournalType; status: JournalStatus;
  narration: string; reference: string | null; sourceType: string; sourceId: string | null; totalDebit: number; totalCredit: number;
  reversalOfId: string | null; reversedById: string | null; rejectionReason: string | null;
  createdBy: string | null; createdByName: string | null; createdAt: string; submittedBy: string | null; submittedAt: string | null;
  approvedBy: string | null; approvedByName: string | null; approvedAt: string | null; postedBy: string | null; postedByName: string | null; postedAt: string | null;
  lines: JournalLine[];
};
export type JournalSummary = { id: string; number: string | null; branchId: string; journalDate: string; type: JournalType; status: JournalStatus; narration: string; reference: string | null; totalDebit: number; createdAt: string };
export type Paged<T> = { items: T[]; page: number; pageSize: number; total: number };

export type TrialBalanceRow = { accountId: string; code: string; name: string; type: AccountType; openingDebit: number; openingCredit: number; periodDebit: number; periodCredit: number; closingDebit: number; closingCredit: number };
export type TrialBalance = { from: string; to: string; rows: TrialBalanceRow[]; totalOpeningDebit: number; totalOpeningCredit: number; totalPeriodDebit: number; totalPeriodCredit: number; totalClosingDebit: number; totalClosingCredit: number; isBalanced: boolean };
export type LedgerEntry = { journalId: string; number: string | null; date: string; narration: string; description: string | null; sourceType: string; debit: number; credit: number; balance: number };
export type AccountLedger = { accountId: string; code: string; name: string; type: AccountType; from: string; to: string; openingBalance: number; entries: LedgerEntry[]; totalDebit: number; totalCredit: number; closingBalance: number };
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
};
export type DocAudit = { createdBy: string | null; createdAt: string; approvedBy?: string | null; approvedAt?: string | null; rejectionReason?: string | null };

export type RequisitionLine = { id: string; lineNo: number; description: string; quantity: number; uom: string; estimatedRate: number; accountId: string | null; orderedQuantity: number };
export type Requisition = DocAudit & {
  id: string; number: string | null; branchId: string; requisitionDate: string; requiredBy: string | null;
  status: "Draft" | "PendingApproval" | "Approved" | "Rejected" | "Closed" | "Cancelled"; notes: string | null; estimatedTotal: number; lines: RequisitionLine[];
};

export type PurchaseOrderLine = {
  id: string; lineNo: number; requisitionLineId: string | null; description: string; accountId: string; quantity: number; uom: string; rate: number; gstRate: number;
  taxableAmount: number; taxAmount: number; receivedQuantity: number; invoicedQuantity: number;
};
export type PurchaseOrder = DocAudit & {
  id: string; number: string | null; branchId: string; supplierId: string; supplierName: string; orderDate: string; expectedDate: string | null;
  status: "Draft" | "PendingApproval" | "Approved" | "Closed" | "Cancelled"; isInterState: boolean; taxableAmount: number; taxAmount: number; totalAmount: number;
  terms: string | null; notes: string | null; lines: PurchaseOrderLine[];
};

export type GoodsReceiptLine = { id: string; lineNo: number; purchaseOrderLineId: string; description: string; uom: string; quantity: number; rate: number; amount: number; invoicedQuantity: number; invoicedAmount: number; gstRate: number };
export type GoodsReceipt = {
  id: string; number: string | null; branchId: string; supplierId: string; supplierName: string; purchaseOrderId: string; purchaseOrderNumber: string | null;
  receiptDate: string; supplierDeliveryNote: string | null; status: "Draft" | "Posted" | "Cancelled"; totalAmount: number; journalId: string | null; notes: string | null;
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
};

export const PAYMENT_MODES = ["BankTransfer", "Cheque", "Upi", "Cash", "Other"] as const;
export type PaymentAllocation = { id: string; supplierInvoiceId: string; invoiceNumber: string | null; supplierInvoiceNumber: string; amount: number };
export type SupplierPayment = DocAudit & {
  id: string; number: string | null; branchId: string; supplierId: string; supplierName: string; paymentDate: string; paidFromAccountId: string; amount: number;
  allocatedAmount: number; mode: (typeof PAYMENT_MODES)[number]; reference: string | null; status: "Draft" | "PendingApproval" | "Posted" | "Cancelled";
  journalId: string | null; notes: string | null; allocations: PaymentAllocation[];
};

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
};
export type CustomerCredit = { customerId: string; creditLimit: number | null; ledgerBalance: number; openOrders: number; exposure: number; available: number | null };
export type Salesperson = { id: string; code: string; name: string; email: string | null; phone: string | null; isActive: boolean };

export type SalesLine = {
  id: string; lineNo: number; description: string; hsnCode: string | null; accountId: string; quantity: number; uom: string; rate: number;
  discountPercent: number; discountAmount: number; taxableAmount: number; gstRate: number; cgst: number; sgst: number; igst: number; total: number;
  sourceLineId: string | null; deliveryLineId: string | null; deliveredQuantity: number | null; invoicedQuantity: number | null;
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
export type DeliveryLine = { id: string; lineNo: number; salesOrderLineId: string; description: string; hsnCode: string | null; uom: string; quantity: number; invoicedQuantity: number; rate: number; discountPercent: number; gstRate: number };
export type Delivery = {
  id: string; number: string | null; branchId: string; customerId: string; customerName: string; salesOrderId: string; salesOrderNumber: string | null;
  deliveryDate: string; status: "Draft" | "Dispatched" | "Delivered" | "Cancelled"; shippingAddress: string | null; transporter: string | null;
  vehicleNumber: string | null; trackingNumber: string | null; dispatchedAt: string | null; deliveredOn: string | null; receivedBy: string | null;
  notes: string | null; createdBy: string | null; createdAt: string; fullyInvoiced: boolean; lines: DeliveryLine[];
};
export type SalesInvoice = PricedDoc & {
  invoiceDate: string; dueDate: string; customerPoNumber: string | null; billingAddress: string | null; shippingAddress: string | null;
  status: "Draft" | "PendingApproval" | "Posted" | "Cancelled"; amountInWords: string; receivedAmount: number; creditedAmount: number; debitedAmount: number;
  outstanding: number; creditHoldNote: string | null; journalId: string | null; rejectionReason: string | null; approvedBy: string | null; approvedAt: string | null;
};
export type ReceiptAllocation = { id: string; salesInvoiceId: string; invoiceNumber: string | null; amount: number };
export type CustomerReceipt = {
  id: string; number: string | null; branchId: string; customerId: string; customerName: string; receiptDate: string; depositAccountId: string; amount: number;
  allocatedAmount: number; mode: (typeof PAYMENT_MODES)[number]; reference: string | null; status: "Draft" | "Posted" | "Cancelled"; journalId: string | null;
  notes: string | null; createdBy: string | null; createdAt: string; allocations: ReceiptAllocation[];
};
export const NOTE_REASONS = ["SalesReturn", "PriceAdjustment", "Discount", "Deficiency", "Other"] as const;
export type CustomerNoteLine = { id: string; lineNo: number; salesInvoiceLineId: string; accountId: string; description: string; quantity: number; rate: number; taxableAmount: number; gstRate: number; cgst: number; sgst: number; igst: number };
export type CustomerNote = {
  id: string; number: string | null; kind: "CreditNote" | "DebitNote"; branchId: string; customerId: string; customerName: string; salesInvoiceId: string;
  invoiceNumber: string | null; noteDate: string; reason: (typeof NOTE_REASONS)[number]; reasonText: string | null; status: "Draft" | "PendingApproval" | "Posted" | "Cancelled";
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
