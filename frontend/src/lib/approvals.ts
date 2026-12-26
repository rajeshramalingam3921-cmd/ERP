/** Where each kind of pending approval is decided. */
export const APPROVAL_PATH: Record<string, string> = {
  journals: "journals?status=PendingApproval", "purchase-requisitions": "purchase-requisitions", "purchase-orders": "purchase-orders",
  "po-amendments": "purchase-orders", "supplier-invoices": "supplier-invoices", "supplier-payments": "supplier-payments",
  "payment-proposals": "payment-proposals", "supplier-banks": "suppliers", "tds-challans": "tds-challans", "sales-orders": "sales-orders",
  "sales-invoices": "sales-invoices", "customer-notes": "customer-notes", "stock-adjustments": "stock-adjustments", "production-orders": "production-orders",
  "standard-costs": "standard-costs", "engineering-changes": "engineering-changes", leave: "attendance",
  advances: "payroll", reimbursements: "payroll", payroll: "payroll", "asset-transactions": "assets", depreciation: "depreciation",
  budgets: "budgets", "year-end": "year-end",
  "supplier-debit-notes": "supplier-debit-notes?status=PendingApproval", "contra-vouchers": "contra-vouchers?status=PendingApproval",
  "customer-refunds": "customer-refunds?status=PendingApproval",
};
