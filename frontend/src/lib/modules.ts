// The ERP module catalogue: one place that drives the sidebar, the module launcher, breadcrumbs
// and the command palette. Every linked item is a working page backed by the API. Capabilities
// that are not built yet are listed under `planned` with no link, so the launcher can show them
// honestly instead of rendering placeholder pages.

export type Perm = string | string[];
export type FeatureStatus = "implemented" | "partial" | "planned";

/** `module`: the switchable module (see the module switches page) this page belongs to, when it differs from the module it is listed under. */
export type ModuleItem = { href: string; label: string; icon: string; perm?: Perm; status?: FeatureStatus; keywords?: string; module?: string };
export type PlannedFeature = { label: string; note?: string };

export type ErpModule = {
  code: string;          // short functional-area code, e.g. "FI/CO"
  name: string;
  icon: string;
  summary: string;
  items: ModuleItem[];
  planned: PlannedFeature[];
};

export const MODULES: ErpModule[] = [
  {
    code: "EXEC", name: "Overview", icon: "◧", summary: "Executive dashboard, KPIs, alerts and pending approvals.",
    items: [
      { href: "dashboard", label: "Dashboard", icon: "◧", keywords: "kpi mis executive overview" },
      { href: "approvals", label: "Approval inbox", icon: "✓", keywords: "pending approvals approve reject workflow inbox" },
      { href: "modules", label: "All modules", icon: "▦", keywords: "launcher apps menu" },
      { href: "notifications", label: "Notifications", icon: "◔", keywords: "alerts approvals inbox" },
    ],
    planned: [],
  },
  {
    code: "FI/CO", name: "Finance & Controlling", icon: "≡", summary: "General ledger, banking, budgets, cost centres, period closing and financial statements.",
    items: [
      { href: "journals", label: "Journals", icon: "≡", perm: "journal.view", keywords: "jv journal entry gl" },
      { href: "accruals", label: "Accruals", icon: "↺", perm: "journal.view", keywords: "accrual auto reversal reversing journal month end provision" },
      { href: "maintenance-costs", label: "Maintenance cost to ledger", icon: "⚒", perm: "journal.view", keywords: "maintenance work order cost labour outside service settlement journal" },
      { href: "account-clearing", label: "Account reconciliation", icon: "⇋", perm: "journal.view", keywords: "open item clearing suspense advance gl account reconciliation match" },
      { href: "accounts", label: "Chart of accounts", icon: "⊞", perm: "accounts.view", keywords: "coa ledger accounts gl" },
      { href: "budgets", label: "Budgets", icon: "◫", perm: "budget.view", keywords: "budget control" },
      { href: "profit-centres", label: "Profit centres", icon: "◎", perm: "accounts.view", keywords: "pca segment profitability responsibility" },
      { href: "internal-orders", label: "Internal orders", icon: "◈", perm: "accounts.view", keywords: "io cost collector event campaign capex" },
      { href: "year-end", label: "Year-end closing", icon: "⊣", perm: ["fy.manage", "journal.approve"], keywords: "period close financial year" },
      { href: "bank", label: "Bank reconciliation", icon: "⇌", perm: "bank.view", keywords: "brs statement" },
      { href: "contra-vouchers", label: "Contra vouchers", icon: "⇆", perm: ["payments.create", "payments.approve", "bank.view"], keywords: "cash bank transfer" },
      { href: "currencies", label: "Multi-currency & Forex", icon: "¤", perm: "company.view", keywords: "fx exchange rate" },
      { href: "assets", label: "Assets", icon: "⌂", perm: "assets.view", keywords: "fixed asset register fa" },
      { href: "asset-verifications", label: "Asset verification", icon: "✓", perm: "assets.view", keywords: "physical verification count tagging audit missing assets" },
      { href: "depreciation", label: "Depreciation", icon: "↘", perm: "assets.view" },
      { href: "reports/assets", label: "Asset reports", icon: "☰", perm: "assets.view" },
    ],
    planned: [
      { label: "Cost allocation cycles" },
      { label: "Profitability analysis (CO-PA)" },
    ],
  },
  {
    code: "TAX", name: "Tax & Compliance", icon: "%", summary: "GST and TDS configuration, challans, returns and reconciliation.",
    items: [
      { href: "tax", label: "Tax setup", icon: "%", perm: "tax.view", keywords: "gst tds hsn rates" },
      { href: "tds-challans", label: "TDS challans", icon: "⇱", perm: ["tax.view", "tds.deposit"] },
      { href: "reports/tax", label: "GST & TDS reports", icon: "☰", perm: "tax.view", keywords: "gstr" },
      { href: "reports/gst-compliance", label: "GST returns & 2B", icon: "✓", perm: "tax.view", keywords: "gstr1 gstr3b 2b reconciliation" },
    ],
    planned: [],
  },
  {
    code: "MM", name: "Procurement", icon: "▣", summary: "Suppliers, requisitions, quotations, purchase orders, receipts, invoice verification and payments.",
    items: [
      { href: "suppliers", label: "Suppliers", icon: "⌂", perm: "suppliers.view", keywords: "vendor master" },
      { href: "purchase-requisitions", label: "Requisitions", icon: "✎", perm: "purchase.view", keywords: "pr purchase requisition" },
      { href: "rfqs", label: "Requests for quotation", icon: "✎", perm: "purchase.view", keywords: "rfq request for quotation tender bid evaluation technical commercial award" },
      { href: "supplier-quotations", label: "Supplier quotations", icon: "✉", perm: "purchase.view", keywords: "rfq quotation comparison" },
      { href: "purchase-contracts", label: "Purchase contracts", icon: "⚖", perm: "purchase.view", keywords: "outline agreement framework contract scheduling" },
      { href: "purchase-orders", label: "Purchase orders", icon: "▣", perm: "purchase.view", keywords: "po" },
      { href: "goods-receipts", label: "Goods receipts", icon: "⇲", perm: "purchase.view", keywords: "grn" },
      { href: "supplier-invoices", label: "Supplier invoices", icon: "▢", perm: "purchase.view", keywords: "purchase bill three way match" },
      { href: "supplier-payments", label: "Supplier payments", icon: "⇱", perm: "purchase.view", keywords: "vendor payment" },
      { href: "payment-proposals", label: "Payment proposals", icon: "⇶", perm: "purchase.view", keywords: "payment run batch due bills vendor" },
      { href: "vendor-reconciliations", label: "Supplier reconciliation", icon: "⇋", perm: "purchase.view", keywords: "vendor statement reconciliation balance confirmation soa" },
      { href: "supplier-debit-notes", label: "Debit notes & returns", icon: "±", perm: "purchase.view", keywords: "purchase return" },
      { href: "landed-costs", label: "Landed cost", icon: "⛟", perm: "inventory.view", keywords: "freight duty" },
      { href: "reports/supplier-scorecard", label: "Supplier evaluation", icon: "★", perm: "purchase.view", keywords: "vendor rating scorecard on time delivery quality" },
    ],
    planned: [],
  },
  {
    code: "SD", name: "Sales & Distribution", icon: "₹", summary: "Customers, pricing, quotations, orders, deliveries, invoicing, receipts and returns.",
    items: [
      { href: "customers", label: "Customers", icon: "☺", perm: "customers.view", keywords: "customer master credit limit" },
      { href: "price-lists", label: "Price lists", icon: "₹", perm: ["sales.view", "purchase.view"], keywords: "pricing discount" },
      { href: "quotations", label: "Quotations", icon: "✉", perm: "sales.view", keywords: "estimate" },
      { href: "sales-contracts", label: "Sales contracts", icon: "⚖", perm: "sales.view", keywords: "quantity contract rate contract outline agreement" },
      { href: "sales-orders", label: "Sales orders", icon: "▣", perm: "sales.view", keywords: "so" },
      { href: "deliveries", label: "Deliveries", icon: "⇱", perm: "sales.view", keywords: "delivery challan dispatch" },
      { href: "pick-lists", label: "Pick lists", icon: "☰", perm: "sales.view", keywords: "picking packing bin store dispatch packing list carton" },
      { href: "sales-invoices", label: "Sales invoices", icon: "▢", perm: "sales.view", keywords: "tax invoice billing" },
      { href: "customer-receipts", label: "Receipts", icon: "⇲", perm: "sales.view", keywords: "customer payment collection" },
      { href: "collections", label: "Collections and dunning", icon: "☎", perm: "sales.view", keywords: "dunning reminder overdue follow up promise to pay" },
      { href: "customer-notes", label: "Credit & debit notes", icon: "±", perm: "sales.view", keywords: "sales return" },
      { href: "customer-refunds", label: "Refunds", icon: "↩", perm: "sales.view" },
      { href: "pos", label: "Retail POS", icon: "▤", perm: ["sales.invoice", "receipts.create"], keywords: "counter billing barcode" },
    ],
    planned: [],
  },
  {
    code: "IM", name: "Inventory", icon: "▦", summary: "Items, stock by warehouse and bin, movements, batches, serials and valuation.",
    items: [
      { href: "items", label: "Items & warehouses", icon: "▦", perm: "inventory.view", keywords: "material master uom" },
      { href: "stock-adjustments", label: "Stock adjustments", icon: "±", perm: "inventory.view", keywords: "physical count opening stock" },
      { href: "cycle-counts", label: "Cycle counting", icon: "↻", perm: "inventory.view", keywords: "abc analysis count sheet stock take due" },
      { href: "stock-transfers", label: "Stock transfers", icon: "⇄", perm: "inventory.view" },
      { href: "inventory/stock-summary", label: "Stock valuation", icon: "₹", perm: "inventory.view" },
      { href: "inventory/movements", label: "Movement ledger", icon: "▤", perm: "inventory.view", keywords: "stock ledger audit trail" },
      { href: "inventory/availability", label: "Availability", icon: "◉", perm: "inventory.view", keywords: "reservations reorder" },
      { href: "inventory/slow-moving", label: "Slow-moving stock", icon: "⧗", perm: "inventory.view", keywords: "dead stock" },
      { href: "inventory/batch-expiry", label: "Batch expiry", icon: "⌛", perm: "inventory.view", keywords: "lot" },
      { href: "inventory/serials", label: "Serial numbers", icon: "#", perm: "inventory.view" },
      { href: "supply-chain", label: "Safety stock & reorder points", icon: "⇶", perm: "inventory.view", module: "SCM", keywords: "safety stock policy reorder level" },
    ],
    planned: [{ label: "Cycle counting of batch and serial items", note: "count them with a stock adjustment" }],
  },
  {
    code: "WM", name: "Warehouse", icon: "◰", summary: "Storage bins and goods in transit between warehouses.",
    items: [
      { href: "warehouse-bins", label: "Warehouse bins", icon: "◰", perm: "inventory.view", keywords: "storage location bin" },
      { href: "inventory/in-transit", label: "Goods in transit", icon: "⇢", perm: "inventory.view" },
    ],
    planned: [
      { label: "Inbound putaway tasks", note: "needs stock kept per bin; stock is kept per warehouse today" },
      { label: "Picking and packing", note: "needs stock kept per bin" }, { label: "Handling units" },
      { label: "Warehouse performance dashboard", note: "needs putaway and picking tasks" },
    ],
  },
  {
    code: "PP", name: "Production Planning", icon: "⚙", summary: "Bills of materials, MRP, production orders and subcontracting.",
    items: [
      { href: "boms", label: "Bills of materials", icon: "❖", perm: "inventory.view", keywords: "bom multi level" },
      { href: "mrp", label: "MRP planning", icon: "∑", perm: "inventory.view", keywords: "material requirements planning" },
      { href: "production-orders", label: "Production orders", icon: "⚙", perm: "inventory.view", keywords: "work order manufacturing" },
      { href: "job-work", label: "Job work & ITC-04", icon: "⇄", perm: "inventory.view", keywords: "subcontracting" },
      { href: "work-centres", label: "Work centres", icon: "⚒", perm: "inventory.view", keywords: "machine line routing operation cost rate capacity" },
      { href: "capacity-planning", label: "Capacity & scheduling", icon: "◷", perm: "inventory.view", keywords: "capacity planning production scheduling work centre load bottleneck reschedule" },
      { href: "standard-costs", label: "Standard costs", icon: "≡", perm: "inventory.view", keywords: "standard costing cost roll-up rollup bom routing benchmark" },
      { href: "reports/production-yield", label: "Production yield & WIP", icon: "◔", perm: "reports.view", keywords: "yield scrap plan attainment work in progress wip valuation" },
      { href: "reports/batch-genealogy", label: "Batch genealogy", icon: "⑂", perm: "reports.view", keywords: "traceability trace lot batch where used recall component supplier customer" },
    ],
    planned: [],
  },
  { code: "MES", name: "Shop Floor (MES)", icon: "⛭", summary: "Work-order execution, OEE and downtime.",
    items: [{ href: "shop-floor", label: "Shop-floor dashboard", icon: "⛭", perm: "inventory.view", keywords: "oee downtime confirmation operator shift scrap rework" }],
    planned: [{ label: "Machine data integration", note: "only from connected machines, never simulated" }] },
  { code: "QM", name: "Quality", icon: "✓", summary: "Inspections, non-conformance and CAPA.",
    items: [
      { href: "quality", label: "Quality overview", icon: "✓", perm: "quality.view", keywords: "supplier quality acceptance reject rate" },
      { href: "inspection-lots", label: "Inspection lots", icon: "⌕", perm: "quality.view", keywords: "incoming in-process final inspection usage decision" },
      { href: "inspection-plans", label: "Inspection plans", icon: "☰", perm: "quality.view", keywords: "characteristics specification limits" },
      { href: "ncrs", label: "Non-conformances & CAPA", icon: "⚠", perm: "quality.view", keywords: "ncr capa corrective preventive root cause" },
      { href: "gauges", label: "Gauges & calibration", icon: "⊘", perm: "quality.view", keywords: "instrument calibration certificate" },
      { href: "reports/rejection-rate", label: "Rejection rate", icon: "✕", perm: "reports.view", keywords: "reject rate supplier item ppm quality performance ncr" },
    ],
    planned: [{ label: "Sampling plans (AQL tables)" }] },
  { code: "PM", name: "Plant Maintenance", icon: "⚒", summary: "Equipment, preventive and breakdown maintenance.",
    items: [
      { href: "maintenance", label: "Maintenance overview", icon: "◧", perm: "maintenance.view", keywords: "mttr mtbf downtime reliability" },
      { href: "equipment", label: "Equipment", icon: "⚒", perm: "maintenance.view", keywords: "machine asset functional location" },
      { href: "maintenance-plans", label: "Maintenance plans", icon: "◷", perm: "maintenance.view", keywords: "preventive pm schedule interval" },
      { href: "maintenance-orders", label: "Maintenance work orders", icon: "≡", perm: "maintenance.view", keywords: "breakdown notification repair corrective" },
    ],
    planned: [{ label: "Counter-based (running hours) maintenance", note: "needs machine counters; none are connected" }] },
  { code: "SCM", name: "Supply Chain", icon: "⇶", summary: "Demand and supply planning across procurement, stock and production.",
    items: [
      { href: "supply-chain", label: "Demand planning", icon: "⇶", perm: "inventory.view", keywords: "forecast safety stock reorder point" },
      { href: "lead-times", label: "Lead-time monitoring", icon: "◷", perm: "purchase.view", keywords: "supplier delivery days on time" },
    ],
    planned: [{ label: "Supplier collaboration portal", note: "needs external supplier logins" }, { label: "Sales and operations planning" }] },
  {
    code: "HR", name: "Human Resources", icon: "☻", summary: "Employees, recruitment, leave, attendance, performance, payroll, settlements and ESS.",
    items: [
      { href: "employees", label: "Employees", icon: "☻", perm: "hr.view", keywords: "staff departments designations" },
      { href: "recruitment", label: "Recruitment & hiring", icon: "✎", perm: "hr.view", keywords: "job requisition candidate interview offer hire applicant" },
      { href: "attendance", label: "Leave & attendance", icon: "◷", perm: "hr.view" },
      { href: "payroll", label: "Payroll", icon: "₹", perm: "payroll.view", keywords: "salary payslip" },
      { href: "statutory-returns", label: "PF / ESI returns", icon: "⇪", perm: "payroll.view", keywords: "pf ecr epfo esi esic challan statutory return uan" },
      { href: "provisions", label: "Provisions", icon: "Σ", perm: "payroll.view", keywords: "gratuity bonus leave encashment" },
      { href: "final-settlements", label: "Full & final", icon: "⇥", perm: "payroll.view" },
      { href: "shifts", label: "Shifts & roster", icon: "◷", perm: "hr.view", keywords: "shift roster rota night" },
      { href: "timesheets", label: "Timesheets", icon: "≡", perm: "hr.view", keywords: "hours project booking" },
      { href: "performance", label: "Performance & KPIs", icon: "★", perm: "hr.view", keywords: "appraisal goal kpi review rating development plan" },
      { href: "training", label: "Training", icon: "✓", perm: "hr.view", keywords: "course certificate certification skill" },
      { href: "ess", label: "Employee self-service", icon: "☺", perm: "company.view", keywords: "ess my profile my payslips my leave my claims self assessment" },
    ],
    planned: [],
  },
  { code: "PLM", name: "Engineering (PLM)", icon: "⌬", summary: "Product versions, CAD drawings and engineering change control.",
    items: [{ href: "engineering-changes", label: "Engineering changes", icon: "⌬", perm: "inventory.view", keywords: "eco ecr ecn change order revision approval" },
      { href: "boms", label: "BOM versions", icon: "⊞", perm: "inventory.view", module: "PP", keywords: "revision history change control" },
      { href: "engineering-drawings", label: "Drawings & CAD specs", icon: "◰", perm: "documents.view", keywords: "cad drawing specification revision blueprint design plm" }],
    planned: [] },
  {
    code: "PS", name: "Projects", icon: "◫", summary: "Projects, WBS, tasks, risks, milestones and project costing.",
    items: [{ href: "projects", label: "Projects & costing", icon: "◫", perm: "reports.view", keywords: "wbs work breakdown milestone tasks risks profitability" },
      { href: "timesheets", label: "Project timesheets", icon: "≡", perm: "hr.view", keywords: "hours resource" }],
    planned: [],
  },
  { code: "EHS", name: "Health & Safety (EHS)", icon: "⚠", summary: "Safety incidents, near-misses, risk matrix, inspections, CAPA and environmental compliance.",
    items: [
      { href: "ehs", label: "Safety & incidents", icon: "⚠", perm: "ehs.view", keywords: "incident near miss injury investigation safety dashboard" },
      { href: "ehs/risks", label: "Hazard & risk matrix", icon: "⊞", perm: "ehs.view", keywords: "hazard risk assessment 5x5 likelihood severity controls" },
      { href: "ehs/inspections", label: "Safety inspections", icon: "✓", perm: "ehs.view", keywords: "inspection checklist audit findings workplace safety" },
      { href: "ehs/capa", label: "EHS CAPA", icon: "↺", perm: "ehs.view", keywords: "corrective preventive action verification escalation" },
      { href: "ehs/environment", label: "Environmental permits", icon: "◫", perm: "ehs.view", keywords: "waste emissions water permit expiry compliance" },
    ],
    planned: [] },
  { code: "TM", name: "Logistics", icon: "⛟", summary: "Transport planning, fleet vehicles, trip sheets and freight.",
    items: [{ href: "shipments", label: "Shipments & POD", icon: "⛟", perm: "sales.view", keywords: "transport order lr lorry vehicle proof of delivery freight" },
      { href: "vehicles", label: "Vehicle master", icon: "⛟", perm: "sales.view", keywords: "fleet truck permit insurance fitness driver compliance" },
      { href: "trips", label: "Route & trip sheets", icon: "⇢", perm: "sales.view", keywords: "trip sheet route stops odometer fuel toll dispatch" },
      { href: "carriers", label: "Carriers", icon: "⚑", perm: "sales.view", keywords: "transporter courier" },
      { href: "transport-report", label: "Carrier performance", icon: "◔", perm: "sales.view", keywords: "freight on time transit" }],
    planned: [] },
  {
    code: "CRM", name: "Customer Service", icon: "★", summary: "Leads, pipeline forecast, campaigns, customer 360, service tickets and AMC.",
    items: [
      { href: "crm", label: "CRM leads", icon: "★", perm: "sales.view", keywords: "opportunity lead inbox" },
      { href: "crm/pipeline", label: "Sales pipeline", icon: "◫", perm: "sales.view", keywords: "pipeline board forecast conversion lost deals" },
      { href: "crm/campaigns", label: "Campaigns & ROI", icon: "✦", perm: "sales.view", keywords: "campaign marketing audience budget roi" },
      { href: "service-tickets", label: "Service & AMC", icon: "⚒", perm: "sales.view", keywords: "complaint warranty" },
      { href: "service-contracts", label: "Service contracts", icon: "▤", perm: "sales.view", keywords: "amc warranty renewal expiry" },
    ],
    planned: [{ label: "Field technician scheduling" }],
  },
  {
    code: "DMS", name: "Documents", icon: "▤", summary: "Controlled document library, version control, approvals, expiry alerts and audit history.",
    items: [
      { href: "documents", label: "Document library", icon: "▤", perm: "documents.view", keywords: "dms controlled document version checkout approval expiry pdf" },
    ],
    planned: [],
  },
  { code: "AI", name: "AI & Automation", icon: "✦", summary: "Assistant, forecasting and document extraction.",
    items: [{ href: "assistant", label: "Business assistant", icon: "✦", perm: "company.view", keywords: "ask question ai help chat" },
      { href: "supply-chain", label: "Demand forecasting", icon: "⇶", perm: "inventory.view", module: "SCM", keywords: "forecast trend" }],
    planned: [{ label: "Invoice and document extraction", note: "needs an AI service the company approves; none is connected" },
      { label: "Free-form questions via a language model", note: "only with an approved service and data controls" }] },
  {
    code: "RPT", name: "Reports", icon: "☰", summary: "Financial statements, ledgers, aging, registers, variance reports and custom report builder.",
    items: [
      { href: "reports/builder", label: "Report builder", icon: "⊞", perm: "reports.view", keywords: "custom report saved reports export csv pdf analytics" },
      { href: "reports/trial-balance", label: "Trial balance", icon: "⚖", perm: "reports.view" },
      { href: "reports/ledger", label: "General ledger", icon: "▤", perm: "reports.view" },
      { href: "reports/cash-book", label: "Cash and bank book", icon: "₹", perm: "reports.view", keywords: "cash book bank book daybook receipts payments" },
      { href: "reports/sales-margin", label: "Sales margin", icon: "%", perm: "reports.view", keywords: "gross margin profit per item customer invoice cogs profitability" },
      { href: "reports/standard-cost-variance", label: "Standard cost variance", icon: "Δ", perm: "reports.view", keywords: "purchase price variance ppv production variance standard actual" },
      { href: "reports/financial-ratios", label: "Financial ratios", icon: "÷", perm: "reports.view", keywords: "current quick ratio debt equity roe roa debtor creditor inventory days liquidity leverage" },
      { href: "reports/profit-and-loss", label: "Profit & loss", icon: "↗", perm: "reports.view" },
      { href: "reports/balance-sheet", label: "Balance sheet", icon: "▥", perm: "reports.view" },
      { href: "reports/cash-flow", label: "Cash flow", icon: "⇅", perm: "reports.view" },
      { href: "reports/cost-centres", label: "Cost centre P&L", icon: "◎", perm: "reports.view" },
      { href: "reports/profit-centres", label: "Profit centre P&L", icon: "◎", perm: "reports.view", keywords: "segment profitability" },
      { href: "reports/consolidation", label: "Group consolidation", icon: "⊞", perm: "reports.view" },
      { href: "reports/budget-vs-actual", label: "Budget vs actual", icon: "◩", perm: "budget.view" },
      { href: "reports/supplier-aging", label: "Payables aging", icon: "⧗", perm: "purchase.view" },
      { href: "reports/supplier-ledger", label: "Supplier ledger", icon: "▤", perm: "purchase.view" },
      { href: "reports/grni", label: "Received not invoiced", icon: "⇄", perm: "purchase.view" },
      { href: "reports/po-variance", label: "PO variance", icon: "≠", perm: "purchase.view" },
      { href: "reports/customer-aging", label: "Receivables aging", icon: "⧗", perm: "sales.view" },
      { href: "reports/customer-ledger", label: "Customer ledger", icon: "▤", perm: "sales.view" },
      { href: "reports/sales-register", label: "Sales register", icon: "☰", perm: "sales.view" },
      { href: "reports/pending-orders", label: "Pending orders", icon: "⧖", perm: "sales.view" },
      { href: "reports/interest-calculation", label: "Overdue interest", icon: "%", perm: "sales.view" },
    ],
    planned: [],
  },
  {
    code: "ADM", name: "Administration", icon: "⚙", summary: "Company setup, users and roles, approvals, data exchange and audit.",
    items: [
      { href: "settings", label: "Company setup", icon: "⚙", perm: "company.view", keywords: "branches financial year number series" },
      { href: "workflows", label: "Approval workflows", icon: "⇶", perm: "company.view", keywords: "approval matrix" },
      { href: "import", label: "Bulk CSV import", icon: "⇪", perm: ["items.manage", "customers.manage", "suppliers.manage", "accounts.manage"] },
      { href: "tally-xml", label: "Tally XML exchange", icon: "⇆", perm: ["reports.view", "items.manage", "customers.manage"] },
      { href: "users", label: "Users & roles", icon: "👥", perm: "users.view", keywords: "permissions rbac" },
      { href: "sod-audit", label: "Segregation of duties", icon: "⚖", perm: ["users.view", "audit.view"], keywords: "sod conflict role separation maker checker security audit" },
      { href: "audit", label: "Audit log", icon: "⌚", perm: "audit.view" },
      { href: "module-switches", label: "Module switches", icon: "⏻", perm: "company.view", keywords: "enable disable modules" },
      { href: "system-health", label: "System health", icon: "♥", perm: "company.manage", keywords: "backup status database migrations monitoring" },
    ],
    planned: [],
  },
];

export function allowed(perm: Perm | undefined, has: (p: string) => boolean): boolean {
  if (!perm) return true;
  return Array.isArray(perm) ? perm.some(has) : has(perm);
}

/** Catalogue modules that a company can switch off, mapped to the switch code the API enforces. Others are always on. */
export const SWITCH_OF: Record<string, string> = { PP: "PP", MES: "PP", QM: "QM", PM: "PM", PLM: "PLM", SCM: "SCM", PS: "PS", TM: "TM", CRM: "CRM", EHS: "EHS" };

/** Parses the company's comma-separated list of switched-off modules. */
export const disabledSet = (stored: string | null | undefined) => new Set((stored ?? "").split(",").map((x) => x.trim().toUpperCase()).filter(Boolean));

/** Whether a page is on for the company: its own switch, else its module's switch. */
export function switchedOn(m: ErpModule, i: ModuleItem, disabled: Set<string>): boolean {
  const code = i.module ?? SWITCH_OF[m.code];
  return !code || !disabled.has(code);
}

/** Modules with only the items this user may open and the company has switched on; modules with nothing open are dropped. */
export function visibleModules(has: (p: string) => boolean, disabled: Set<string> = new Set()): ErpModule[] {
  return MODULES.map((m) => ({ ...m, items: m.items.filter((i) => allowed(i.perm, has) && switchedOn(m, i, disabled)) })).filter((m) => m.items.length > 0);
}

/** Longest catalogue href matching the current path, for breadcrumbs and active state. */
export function locate(path: string): { module: ErpModule; item: ModuleItem } | null {
  let best: { module: ErpModule; item: ModuleItem } | null = null;
  for (const m of MODULES) for (const i of m.items) {
    if (path === i.href || path.startsWith(i.href + "/")) {
      if (!best || i.href.length > best.item.href.length) best = { module: m, item: i };
    }
  }
  return best;
}
