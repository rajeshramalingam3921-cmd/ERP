// Module overview dashboards (API: /overview/* and /manufacturing/overview). Every figure comes from saved documents or the ledger.

export type Kpi = { key: string; label: string; value: number | null; previous: number | null; unit: "inr" | "count" | "quantity" | "ratio" | "percent"; trend: (number | null)[]; note?: string | null };
export type OverviewPeriod = { from: string; to: string; previousFrom: string; previousTo: string; monthStarts: string[]; months: string[] };
type Base = { period: OverviewPeriod; kpis: Kpi[] };

export type AgingBuckets = { asOf: string; notDue: number; days1To30: number; days31To60: number; days61To90: number; over90: number; total: number };
export type PnlFigures = { revenue: number; costOfGoodsSold: number; grossProfit: number; other: number; netProfit: number; netMarginPercent: number | null };
export type CloseStep = { key: string; label: string; state: "done" | "pending" | "na"; detail: string; link: string | null };
export type FinanceOverview = Base & {
  trialBalanceFrom: string; trialBalance: { type: string; debit: number; credit: number }[]; trialBalanceDebit: number; trialBalanceCredit: number; trialBalanceBalanced: boolean;
  payables: AgingBuckets | null; receivables: AgingBuckets | null;
  paymentsDue: { supplierInvoiceId: string; number: string | null; supplierName: string; dueDate: string; daysOverdue: number; outstanding: number }[] | null; paymentsDueTotal: number;
  cashBalance: number; bankBalance: number; month: PnlFigures; yearToDate: PnlFigures; yearFrom: string;
  expenseVsBudget: { month: string; actual: number; budget: number | null }[]; hasBudget: boolean; periodClose: CloseStep[];
};

export type ProcurementOverview = Base & {
  requisitions: { id: string; number: string | null; date: string; description: string; amount: number; status: string }[];
  rfqs: { id: string; number: string | null; date: string; description: string; suppliersInvited: number; quotesReceived: number; status: string }[];
  openPurchaseOrders: number; overduePurchaseOrders: number;
  openOrders: { id: string; number: string | null; supplier: string; value: number; expectedDate: string | null; state: string }[];
  receipts: { id: string; number: string | null; purchaseOrderNumber: string | null; supplier: string; date: string; value: number; status: string }[];
  contracts: { id: string; number: string | null; supplier: string; validTo: string; daysLeft: number }[];
  suppliers: { supplierId: string; name: string; onTimePercent: number | null; returnPercent: number | null; score: number | null; grade: string }[];
  supplierFrom: string; spendByCategory: { name: string; amount: number }[];
};

export type InventoryOverview = Base & {
  warehouses: { warehouseId: string; code: string; name: string; quantity: number; value: number; sharePercent: number | null }[];
  trend: { month: string; value: number; quantity: number }[];
  movements: { date: string; sourceNumber: string | null; sourceType: string; itemCode: string; itemName: string; warehouse: string; quantity: number }[];
  batches: { batchNo: string; itemCode: string; itemName: string; firstReceived: string; expiryDate: string | null; onHand: number }[];
  cycleCounts: { id: string; number: string | null; warehouse: string; countDate: string; lines: number; counted: number; variances: number }[];
  lowStock: { itemId: string; code: string; name: string; onHand: number; reorderLevel: number; reorderQuantity: number }[];
  belowReorder: number; hold: { qualityQuantity: number; qualityValue: number; blockedQuantity: number; blockedValue: number; items: number }; binNote: string;
};

export type SalesOverview = Base & {
  crmOn: boolean;
  quotations: { id: string; number: string | null; customer: string; value: number; validUntil: string | null; status: string }[];
  openOrderCount: number;
  openOrders: { id: string; number: string | null; customer: string; value: number; expectedDeliveryDate: string | null; state: string; late: boolean }[];
  dispatch: { toPick: number; toDispatch: number; inTransit: number; deliveredInMonth: number };
  invoices: { invoices: number; invoiced: number; settled: number; open: number; overdue: number; paid: number; partlyPaid: number; unpaid: number };
  returns: { notes: number; value: number; posted: number; pending: number };
  margin: { month: string; revenue: number; margin: number; marginPercent: number | null }[] | null;
  topCustomers: { customerId: string; name: string; sales: number; sharePercent: number | null; previous: number }[];
};

export type ProductionOverview = Base & {
  statuses: { status: string; count: number }[]; onHold: number;
  orders: { id: string; number: string | null; itemCode: string; itemName: string; plannedQuantity: number; completedQuantity: number; plannedDate: string | null; status: string; onHold: boolean }[];
  shortages: { itemId: string; itemCode: string; itemName: string; warehouse: string; required: number; available: number; short: number }[];
  averageLeadDays: number | null; boms: number; workCentres: number;
};
