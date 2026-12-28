// The ERP module catalogue: one place that drives the sidebar, the module launcher, breadcrumbs
// and the command palette. Every linked item is a working page backed by the API. Capabilities
// that are not built yet are listed under `planned` with no link, so the launcher can show them
// honestly instead of rendering placeholder pages.

/** One permission, any of a list, or every one of `all` (pages whose API asks for more than one). */
export type Perm = string | string[] | { all: string[] };
export type FeatureStatus = "implemented" | "partial" | "planned";

/**
 * `module`: the switchable module (see the module switches page) this page belongs to, when it differs from the module it is listed under.
 * `alias`: a second entry for a page whose home is another module (for example the module overviews listed again on the executive
 * dashboard). Aliases never decide breadcrumbs and carry their own label so no two menu links share a name.
 */
export type ModuleItem = { href: string; label: string; icon: string; perm?: Perm; status?: FeatureStatus; keywords?: string; module?: string; alias?: boolean };
export type PlannedFeature = { label: string; note?: string };
/** A numbered menu section ("2.1 General Ledger"). `num` is empty for the module's own overview. */
export type ModuleSection = { num: string; label: string; items: ModuleItem[]; planned?: PlannedFeature[] };

export type ErpModule = {
  num: string;           // menu number, "01" to "17"
  code: string;          // short functional-area code, e.g. "FI/CO"
  name: string;
  icon: string;
  summary: string;
  sections: ModuleSection[];
  /** Every page of the module, in menu order (derived from the sections). */
  items: ModuleItem[];
  /** Every planned capability of the module (derived from the sections plus module-level ones). */
  planned: PlannedFeature[];
};

type ModuleDef = Omit<ErpModule, "items" | "planned"> & { planned?: PlannedFeature[] };
const mod = (m: ModuleDef): ErpModule => ({
  ...m,
  items: m.sections.flatMap((s) => s.items),
  planned: [...m.sections.flatMap((s) => s.planned ?? []), ...(m.planned ?? [])],
});
const sec = (num: string, label: string, items: ModuleItem[], planned?: PlannedFeature[]): ModuleSection => ({ num, label, items, planned });

export const MODULES: ErpModule[] = [
  mod({
    num: "01", code: "EXEC", name: "Executive Dashboard", icon: "◧", summary: "Business overview, module overviews, approvals and alerts.",
    sections: [
      sec("1.1", "Business Overview", [{ href: "dashboard", label: "Dashboard", icon: "◧", keywords: "kpi mis executive overview business" }]),
      sec("1.2", "Finance Overview", [{ href: "finance", label: "Finance overview", icon: "≡", perm: "reports.view", alias: true, keywords: "finance kpi" }]),
      sec("1.3", "Manufacturing Overview", [{ href: "production-planning", label: "Manufacturing overview", icon: "⚙", perm: "inventory.view", module: "PP", alias: true, keywords: "production kpi" }]),
      sec("1.4", "Inventory Overview", [{ href: "inventory", label: "Inventory overview", icon: "▦", perm: "inventory.view", alias: true, keywords: "stock kpi" }]),
      sec("1.5", "Sales Overview", [{ href: "sales", label: "Sales overview", icon: "₹", perm: "sales.view", alias: true, keywords: "sales kpi" }]),
      sec("1.6", "Procurement Overview", [{ href: "procurement", label: "Procurement overview", icon: "▣", perm: "purchase.view", alias: true, keywords: "purchase kpi spend" }]),
      sec("1.7", "Quality Overview", [{ href: "quality", label: "Quality overview", icon: "✓", perm: "quality.view", module: "QM", alias: true, keywords: "supplier quality acceptance reject rate" }]),
      sec("1.8", "Maintenance Overview", [{ href: "maintenance", label: "Maintenance overview", icon: "⚒", perm: "maintenance.view", module: "PM", alias: true, keywords: "mttr mtbf downtime reliability" }]),
      sec("1.9", "My Tasks", [{ href: "my-tasks", label: "My tasks", icon: "☑", keywords: "to do todo reminder assigned follow up" }]),
      sec("1.10", "My Approvals", [{ href: "approvals", label: "My approvals", icon: "✔", keywords: "approve reject pending inbox maker checker" }]),
      sec("1.11", "Alerts & Notifications", [{ href: "notifications", label: "Notifications", icon: "◔", keywords: "alerts approvals inbox" }]),
      sec("1.12", "KPI Dashboards", [{ href: "kpi-dashboards", label: "My KPI dashboard", icon: "◫", keywords: "kpi board tiles metrics favourite" }]),
    ],
  }),
  mod({
    num: "02", code: "FI/CO", name: "Finance & Accounting", icon: "≡", summary: "General ledger, payables, receivables, banking, assets, controlling, budgets, tax, statements and period close.",
    sections: [
      sec("", "Overview", [{ href: "finance", label: "Overview", icon: "◧", perm: "reports.view", keywords: "finance dashboard kpi aging cash" }]),
      sec("2.1", "General Ledger (GL)", [
        { href: "journals", label: "Journals", icon: "≡", perm: "journal.view", keywords: "jv journal entry gl" },
        { href: "accounts", label: "Chart of accounts", icon: "⊞", perm: "accounts.view", keywords: "coa ledger accounts gl" },
        { href: "accruals", label: "Accruals", icon: "↺", perm: "journal.view", keywords: "accrual auto reversal reversing journal month end provision" },
        { href: "account-clearing", label: "Account reconciliation", icon: "⇋", perm: "journal.view", keywords: "open item clearing suspense advance gl account reconciliation match" },
        { href: "reports/ledger", label: "General ledger", icon: "▤", perm: "reports.view" },
        { href: "reports/trial-balance", label: "Trial balance", icon: "⚖", perm: "reports.view" },
      ]),
      sec("2.2", "Accounts Payable (AP)", [
        { href: "supplier-invoices", label: "Supplier invoices", icon: "▢", perm: "purchase.view", keywords: "purchase bill three way match ap" },
        { href: "supplier-payments", label: "Supplier payments", icon: "⇱", perm: "purchase.view", keywords: "vendor payment" },
        { href: "payment-proposals", label: "Payment proposals", icon: "⇶", perm: "purchase.view", keywords: "payment run batch due bills vendor" },
        { href: "vendor-reconciliations", label: "Supplier reconciliation", icon: "⇋", perm: "purchase.view", keywords: "vendor statement reconciliation balance confirmation soa" },
        { href: "reports/supplier-aging", label: "Payables aging", icon: "⧗", perm: "purchase.view" },
        { href: "reports/supplier-ledger", label: "Supplier ledger", icon: "▤", perm: "purchase.view" },
        { href: "reports/grni", label: "Received not invoiced", icon: "⇄", perm: "purchase.view" },
      ]),
      sec("2.3", "Accounts Receivable (AR)", [
        { href: "customer-receipts", label: "Receipts", icon: "⇲", perm: "sales.view", keywords: "customer payment collection ar" },
        { href: "collections", label: "Collections and dunning", icon: "☎", perm: "sales.view", keywords: "dunning reminder overdue follow up promise to pay" },
        { href: "customer-refunds", label: "Refunds", icon: "↩", perm: "sales.view" },
        { href: "reports/customer-aging", label: "Receivables aging", icon: "⧗", perm: "sales.view" },
        { href: "reports/customer-ledger", label: "Customer ledger", icon: "▤", perm: "sales.view" },
        { href: "reports/interest-calculation", label: "Overdue interest", icon: "%", perm: "sales.view" },
      ]),
      sec("2.4", "Bank Accounting", [
        { href: "bank", label: "Bank reconciliation", icon: "⇌", perm: "bank.view", keywords: "brs statement" },
        { href: "contra-vouchers", label: "Contra vouchers", icon: "⇆", perm: ["payments.create", "payments.approve", "bank.view"], keywords: "cash bank transfer" },
        { href: "reports/cash-book", label: "Cash and bank book", icon: "₹", perm: "reports.view", keywords: "cash book bank book daybook receipts payments" },
        { href: "currencies", label: "Multi-currency & Forex", icon: "¤", perm: "company.view", keywords: "fx exchange rate" },
      ]),
      sec("2.5", "Fixed Assets", [
        { href: "assets", label: "Assets", icon: "⌂", perm: "assets.view", keywords: "fixed asset register fa" },
        { href: "asset-verifications", label: "Asset verification", icon: "✓", perm: "assets.view", keywords: "physical verification count tagging audit missing assets" },
        { href: "depreciation", label: "Depreciation", icon: "↘", perm: "assets.view" },
        { href: "reports/assets", label: "Asset reports", icon: "☰", perm: "assets.view" },
      ]),
      sec("2.6", "Cost Centers", [
        { href: "reports/cost-centres", label: "Cost centre P&L", icon: "◎", perm: "reports.view", keywords: "cost centre controlling" },
        { href: "profit-centres", label: "Profit centres", icon: "◎", perm: "accounts.view", keywords: "pca segment profitability responsibility" },
        { href: "reports/profit-centres", label: "Profit centre P&L", icon: "◎", perm: "reports.view", keywords: "segment profitability" },
        { href: "internal-orders", label: "Internal orders", icon: "◈", perm: "accounts.view", keywords: "io cost collector event campaign capex" },
      ], [{ label: "Cost allocation cycles" }, { label: "Profitability analysis (CO-PA)" }]),
      sec("2.7", "Product Costing", [
        { href: "standard-costs", label: "Standard costs", icon: "≡", perm: "inventory.view", module: "PP", keywords: "standard costing cost roll-up rollup bom routing benchmark" },
        { href: "reports/standard-cost-variance", label: "Standard cost variance", icon: "Δ", perm: "reports.view", keywords: "purchase price variance ppv production variance standard actual" },
      ]),
      sec("2.8", "Budget & Control", [
        { href: "budgets", label: "Budgets", icon: "◫", perm: "budget.view", keywords: "budget control" },
        { href: "reports/budget-vs-actual", label: "Budget vs actual", icon: "◩", perm: "budget.view" },
      ]),
      sec("2.9", "Tax Management (GST/TDS)", [
        { href: "tax", label: "Tax setup", icon: "%", perm: "tax.view", keywords: "gst tds hsn rates" },
        { href: "tds-challans", label: "TDS challans", icon: "⇱", perm: ["tax.view", "tds.deposit"] },
        { href: "reports/tax", label: "GST & TDS reports", icon: "☰", perm: "tax.view", keywords: "gstr" },
        { href: "reports/gst-compliance", label: "GST returns & 2B", icon: "✓", perm: "tax.view", keywords: "gstr1 gstr3b 2b reconciliation" },
      ]),
      sec("2.10", "Financial Statements", [
        { href: "reports/profit-and-loss", label: "Profit & loss", icon: "↗", perm: "reports.view" },
        { href: "reports/balance-sheet", label: "Balance sheet", icon: "▥", perm: "reports.view" },
        { href: "reports/cash-flow", label: "Cash flow", icon: "⇅", perm: "reports.view" },
        { href: "reports/financial-ratios", label: "Financial ratios", icon: "÷", perm: "reports.view", keywords: "current quick ratio debt equity roe roa debtor creditor inventory days liquidity leverage" },
        { href: "reports/consolidation", label: "Group consolidation", icon: "⊞", perm: "reports.view" },
      ]),
      sec("2.11", "Period Close", [
        { href: "year-end", label: "Year-end closing", icon: "⊣", perm: ["fy.manage", "journal.approve"], keywords: "period close financial year" },
      ]),
    ],
  }),
  mod({
    num: "03", code: "MM", name: "Materials Management (Procurement)", icon: "▣", summary: "Material and supplier masters, requisitions, RFQs, purchase orders, contracts, receipts and supplier returns.",
    sections: [
      sec("", "Overview", [{ href: "procurement", label: "Overview", icon: "◧", perm: "purchase.view", keywords: "procurement dashboard spend open po" }]),
      sec("3.1", "Material Master", [{ href: "items", label: "Items & warehouses", icon: "▦", perm: "inventory.view", keywords: "material master uom" }]),
      sec("3.2", "Supplier Management", [
        { href: "suppliers", label: "Suppliers", icon: "⌂", perm: "suppliers.view", keywords: "vendor master" },
        { href: "reports/supplier-scorecard", label: "Supplier evaluation", icon: "★", perm: "purchase.view", keywords: "vendor rating scorecard on time delivery quality" },
        { href: "lead-times", label: "Lead-time monitoring", icon: "◷", perm: "purchase.view", module: "SCM", keywords: "supplier delivery days on time" },
      ]),
      sec("3.3", "Purchase Requisition (PR)", [{ href: "purchase-requisitions", label: "Requisitions", icon: "✎", perm: "purchase.view", keywords: "pr purchase requisition" }]),
      sec("3.4", "Request for Quotation (RFQ)", [
        { href: "rfqs", label: "Requests for quotation", icon: "✎", perm: "purchase.view", keywords: "rfq request for quotation tender bid evaluation technical commercial award" },
        { href: "supplier-quotations", label: "Supplier quotations", icon: "✉", perm: "purchase.view", keywords: "rfq quotation comparison" },
      ]),
      sec("3.5", "Purchase Orders (PO)", [{ href: "purchase-orders", label: "Purchase orders", icon: "▣", perm: "purchase.view", keywords: "po" }]),
      sec("3.6", "Contracts & Rate Agreements", [{ href: "purchase-contracts", label: "Purchase contracts", icon: "⚖", perm: "purchase.view", keywords: "outline agreement framework contract scheduling rate" }]),
      sec("3.7", "Goods Receipt (GRN)", [
        { href: "goods-receipts", label: "Goods receipts", icon: "⇲", perm: "purchase.view", keywords: "grn" },
        { href: "landed-costs", label: "Landed cost", icon: "⛟", perm: "inventory.view", keywords: "freight duty" },
      ]),
      sec("3.8", "Service Procurement", [{ href: "service-entry-sheets", label: "Service entry sheets", icon: "✎", perm: "purchase.view", keywords: "ses service po amc contract labour work done" }]),
      sec("3.9", "Supplier Returns", [{ href: "supplier-debit-notes", label: "Debit notes & returns", icon: "±", perm: "purchase.view", keywords: "purchase return" }]),
      sec("3.10", "Procurement Planning (MRP)", [{ href: "mrp", label: "Purchase planning (MRP)", icon: "∑", perm: "inventory.view", module: "PP", alias: true, keywords: "material requirements planning purchase suggestions" }]),
      sec("3.11", "Procurement Reports", [
        { href: "reports/purchase-register", label: "Purchase register", icon: "☰", perm: "purchase.view", keywords: "purchase register inward supplier bills debit notes gst" },
        { href: "reports/po-variance", label: "PO variance", icon: "≠", perm: "purchase.view" },
      ]),
    ],
  }),
  mod({
    num: "04", code: "IM", name: "Inventory & Warehouse", icon: "▦", summary: "Warehouses and bins, stock, movements, batches and serials, quality hold, counting, adjustments and replenishment.",
    sections: [
      sec("", "Overview", [{ href: "inventory", label: "Overview", icon: "◧", perm: "inventory.view", keywords: "inventory dashboard stock value warehouse" }]),
      sec("4.1", "Warehouse Setup", [{ href: "warehouse-bins", label: "Warehouse bins", icon: "◰", perm: "inventory.view", keywords: "storage location bin putaway utilisation transfer" }],
        [{ label: "Handling units" }]),
      sec("4.2", "Stock Management", [
        { href: "inventory/stock-summary", label: "Stock valuation", icon: "₹", perm: "inventory.view" },
        { href: "inventory/availability", label: "Availability", icon: "◉", perm: "inventory.view", keywords: "reservations reorder" },
      ]),
      sec("4.3", "Stock Movements", [
        { href: "inventory/movements", label: "Movement ledger", icon: "▤", perm: "inventory.view", keywords: "stock ledger audit trail" },
        { href: "stock-transfers", label: "Stock transfers", icon: "⇄", perm: "inventory.view" },
        { href: "inventory/in-transit", label: "Goods in transit", icon: "⇢", perm: "inventory.view" },
      ]),
      sec("4.4", "Material Issue (Production)", [{ href: "production-orders", label: "Material issue", icon: "⇥", perm: "inventory.view", module: "PP", alias: true, keywords: "issue components production order backflush" }]),
      sec("4.5", "Batch / Serial Tracking", [
        { href: "inventory/batch-expiry", label: "Batch expiry", icon: "⌛", perm: "inventory.view", keywords: "lot batch" },
        { href: "inventory/serials", label: "Serial numbers", icon: "#", perm: "inventory.view" },
      ]),
      sec("4.6", "Quality Hold / Quarantine", [{ href: "inspection-lots", label: "Quality hold (inspection lots)", icon: "⌕", perm: "quality.view", module: "QM", alias: true, keywords: "quality hold quarantine blocked stock release" }]),
      sec("4.7", "Physical Inventory", [{ href: "cycle-counts", label: "Cycle counting", icon: "↻", perm: "inventory.view", keywords: "abc analysis count sheet stock take due physical" }],
        [{ label: "Cycle counting of batch and serial items", note: "count them with a stock adjustment" }]),
      sec("4.8", "Stock Adjustment", [{ href: "stock-adjustments", label: "Stock adjustments", icon: "±", perm: "inventory.view", keywords: "physical count opening stock" }]),
      sec("4.9", "Replenishment & Reorder", [{ href: "supply-chain", label: "Safety stock & reorder points", icon: "⇶", perm: "inventory.view", module: "SCM", alias: true, keywords: "safety stock policy reorder level replenishment" }]),
      sec("4.10", "Inventory Reports", [{ href: "inventory/slow-moving", label: "Slow-moving stock", icon: "⧗", perm: "inventory.view", keywords: "dead stock" }]),
    ],
  }),
  mod({
    num: "05", code: "SD", name: "Sales & Distribution", icon: "₹", summary: "Customers, enquiries, quotations, pricing, orders, deliveries, billing, returns and notes.",
    sections: [
      sec("", "Overview", [{ href: "sales", label: "Overview", icon: "◧", perm: "sales.view", keywords: "sales dashboard pipeline funnel" }]),
      sec("5.1", "Customer Master", [{ href: "customers", label: "Customers", icon: "☺", perm: "customers.view", keywords: "customer master credit limit" }]),
      sec("5.2", "Sales Enquiry", [{ href: "sales-enquiries", label: "Sales enquiries", icon: "?", perm: "sales.view", keywords: "enquiry inquiry request for price prospect lead" }]),
      sec("5.3", "Sales Quotation", [{ href: "quotations", label: "Quotations", icon: "✉", perm: "sales.view", keywords: "estimate" }]),
      sec("5.4", "Pricing & Discounts", [
        { href: "price-lists", label: "Price lists", icon: "₹", perm: ["sales.view", "purchase.view"], keywords: "pricing discount" },
        { href: "sales-contracts", label: "Sales contracts", icon: "⚖", perm: "sales.view", keywords: "quantity contract rate contract outline agreement" },
      ]),
      sec("5.5", "Sales Orders", [{ href: "sales-orders", label: "Sales orders", icon: "▣", perm: "sales.view", keywords: "so" }]),
      sec("5.6", "Delivery Management", [
        { href: "deliveries", label: "Deliveries", icon: "⇱", perm: "sales.view", keywords: "delivery challan dispatch" },
        { href: "pick-lists", label: "Pick lists", icon: "☰", perm: "sales.view", keywords: "picking packing bin store dispatch packing list carton" },
      ]),
      sec("5.7", "Billing (Sales Invoice)", [
        { href: "sales-invoices", label: "Sales invoices", icon: "▢", perm: "sales.view", keywords: "tax invoice billing" },
        { href: "pos", label: "Retail POS", icon: "▤", perm: ["sales.invoice", "receipts.create"], keywords: "counter billing barcode" },
      ]),
      sec("5.8", "Customer Returns", [{ href: "sales-returns", label: "Customer returns register", icon: "↩", perm: "sales.view", keywords: "sales return credit note goods back" }]),
      sec("5.9", "Credit / Debit Notes", [{ href: "customer-notes", label: "Credit & debit notes", icon: "±", perm: "sales.view", keywords: "sales return" }]),
      sec("5.10", "Sales Reports", [
        { href: "reports/sales-register", label: "Sales register", icon: "☰", perm: "sales.view" },
        { href: "reports/pending-orders", label: "Pending orders", icon: "⧖", perm: "sales.view" },
        { href: "reports/sales-margin", label: "Sales margin", icon: "%", perm: { all: ["reports.view", "inventory.view"] }, keywords: "gross margin profit per item customer invoice cogs profitability" },
      ]),
    ],
  }),
  mod({
    num: "06", code: "PP", name: "Production Planning (PP)", icon: "⚙", summary: "Bills of materials, routings, demand planning, MRP, production orders and subcontracting.",
    sections: [
      sec("", "Overview", [{ href: "production-planning", label: "Overview", icon: "◧", perm: "inventory.view", keywords: "planning dashboard production kpi" }]),
      sec("6.1", "Bill of Materials (BOM)", [{ href: "boms", label: "Bills of materials", icon: "❖", perm: "inventory.view", keywords: "bom multi level versions" }]),
      sec("6.2", "Routing & Work Centers", [{ href: "work-centres", label: "Work centres", icon: "⚒", perm: "inventory.view", keywords: "machine line routing operation cost rate capacity" }]),
      sec("6.3", "Demand Planning & Forecasting", [{ href: "supply-chain", label: "Demand planning", icon: "⇶", perm: "inventory.view", module: "SCM", keywords: "forecast trend safety stock reorder point" }]),
      sec("6.5", "Material Requirements (MRP)", [{ href: "mrp", label: "MRP planning", icon: "∑", perm: "inventory.view", keywords: "material requirements planning" }]),
      sec("6.6", "Capacity Planning", [{ href: "capacity-planning", label: "Capacity & scheduling", icon: "◷", perm: "inventory.view", keywords: "capacity planning production scheduling work centre load bottleneck reschedule" }]),
      sec("6.7", "Production Scheduling", [{ href: "capacity-planning", label: "Production scheduling", icon: "◷", perm: "inventory.view", alias: true, keywords: "schedule reschedule work centre load" }]),
      sec("6.8", "Production Orders", [{ href: "production-orders", label: "Production orders", icon: "⚙", perm: "inventory.view", keywords: "work order manufacturing" }]),
      sec("6.9", "Subcontracting", [{ href: "job-work", label: "Job work & ITC-04", icon: "⇄", perm: "inventory.view", keywords: "subcontracting" }]),
      sec("6.10", "Planning Reports", [{ href: "reports/production-yield", label: "Production yield & WIP", icon: "◔", perm: "reports.view", keywords: "yield scrap plan attainment work in progress wip valuation" }]),
    ],
    planned: [{ label: "Sales and operations planning" }, { label: "Supplier collaboration portal", note: "needs external supplier logins" }],
  }),
  mod({
    num: "07", code: "MES", name: "Manufacturing Execution (MES)", icon: "⛭", summary: "Shop-floor execution: confirmations, material consumption, time, downtime, rework, scrap and traceability.",
    sections: [
      sec("7.1", "Shop Floor Dashboard", [{ href: "shop-floor", label: "Shop-floor dashboard", icon: "⛭", perm: "inventory.view", keywords: "oee downtime confirmation operator shift scrap rework" }]),
      sec("7.2", "Production Execution", [{ href: "production-orders", label: "Production execution", icon: "▶", perm: "inventory.view", alias: true, keywords: "release start complete production order" }]),
      sec("7.3", "Operation Start / Complete", [{ href: "operation-clock", label: "Operation clock", icon: "⏱", perm: "inventory.view", module: "PP", keywords: "start stop timer setup run downtime operator" }]),
      sec("7.4", "Material Consumption", [{ href: "production-orders", label: "Material consumption", icon: "⇥", perm: "inventory.view", alias: true, keywords: "issue backflush components" }]),
      sec("7.5", "Labour & Machine Time", [{ href: "shop-floor", label: "Labour & machine time", icon: "◷", perm: "inventory.view", alias: true, keywords: "setup run minutes hours confirmation" }]),
      sec("7.6", "Downtime Recording", [{ href: "shop-floor", label: "Downtime recording", icon: "⏸", perm: "inventory.view", alias: true, keywords: "downtime reason breakdown changeover" }]),
      sec("7.7", "Finished Goods Receipt", [{ href: "production-orders", label: "Finished goods receipt", icon: "⇲", perm: "inventory.view", alias: true, keywords: "fg receipt complete production order" }]),
      sec("7.8", "Rework & Scrap", [{ href: "shop-floor", label: "Rework & scrap", icon: "↻", perm: "inventory.view", alias: true, keywords: "rework scrap quantity" }]),
      sec("7.9", "Production Traceability", [{ href: "reports/batch-genealogy", label: "Batch genealogy", icon: "⑂", perm: "reports.view", keywords: "traceability trace lot batch where used recall component supplier customer" }]),
      sec("7.10", "Production Reports", [{ href: "reports/production-yield", label: "Production reports", icon: "◔", perm: "reports.view", alias: true, keywords: "yield scrap wip" }]),
    ],
    planned: [{ label: "Machine data integration", note: "only from connected machines, never simulated" }],
  }),
  mod({
    num: "08", code: "QM", name: "Quality Management (QM)", icon: "✓", summary: "Quality master data, inspection plans, incoming, in-process and final inspection, non-conformance and CAPA.",
    sections: [
      sec("", "Overview", [{ href: "quality", label: "Overview", icon: "◧", perm: "quality.view", keywords: "quality dashboard acceptance" }]),
      sec("8.1", "Quality Master Data", [{ href: "gauges", label: "Gauges & calibration", icon: "⊘", perm: "quality.view", keywords: "instrument calibration certificate master" }]),
      sec("8.2", "Inspection Plans", [{ href: "inspection-plans", label: "Inspection plans", icon: "☰", perm: "quality.view", keywords: "characteristics specification limits" }]),
      sec("8.3", "Incoming Inspection (IQC)", [{ href: "inspection-lots", label: "Inspection lots", icon: "⌕", perm: "quality.view", keywords: "incoming in-process final inspection usage decision iqc" }]),
      sec("8.4", "In-process Inspection (IPQC)", [{ href: "inspection-lots", label: "In-process inspection", icon: "⌕", perm: "quality.view", alias: true, keywords: "ipqc production order lot" }]),
      sec("8.5", "Final Inspection (FQC)", [{ href: "inspection-lots", label: "Final inspection", icon: "⌕", perm: "quality.view", alias: true, keywords: "fqc final lot" }]),
      sec("8.6", "Test Results & Decisions", [{ href: "inspection-lots", label: "Results & usage decisions", icon: "✓", perm: "quality.view", alias: true, keywords: "result accept reject usage decision" }]),
      sec("8.7", "Non-Conformance (NCR)", [{ href: "ncrs", label: "Non-conformances & CAPA", icon: "⚠", perm: "quality.view", keywords: "ncr capa corrective preventive root cause" }]),
      sec("8.8", "Corrective & Preventive (CAPA)", [{ href: "ncrs", label: "CAPA actions", icon: "✓", perm: "quality.view", alias: true, keywords: "capa corrective preventive action" }]),
      sec("8.9", "Supplier / Customer Complaints", [{ href: "complaints", label: "Complaints", icon: "☹", perm: "quality.view", module: "QM", keywords: "customer complaint supplier complaint claim defect ncr" }]),
      sec("8.10", "Quality Reports", [{ href: "reports/rejection-rate", label: "Rejection rate", icon: "✕", perm: { all: ["reports.view", "quality.view"] }, keywords: "reject rate supplier item ppm quality performance ncr" }]),
    ],
    planned: [{ label: "Sampling plans (AQL tables)" }],
  }),
  mod({
    num: "09", code: "PM", name: "Plant Maintenance (EAM)", icon: "⚒", summary: "Equipment, breakdown and preventive maintenance, work orders, calibration and maintenance cost.",
    sections: [
      sec("", "Overview", [{ href: "maintenance", label: "Overview", icon: "◧", perm: "maintenance.view", keywords: "maintenance dashboard mttr mtbf" }]),
      sec("9.1", "Equipment Master", [{ href: "equipment", label: "Equipment", icon: "⚒", perm: "maintenance.view", keywords: "machine asset functional location" }]),
      sec("9.2", "Maintenance Requests", [{ href: "maintenance-requests", label: "Maintenance requests", icon: "✆", module: "PM", keywords: "maintenance request report problem breakdown notification approve" }]),
      sec("9.3", "Breakdown Reports", [{ href: "maintenance-orders", label: "Breakdown work orders", icon: "⚠", perm: "maintenance.view", alias: true, keywords: "breakdown repair" }]),
      sec("9.4", "Preventive Maintenance", [{ href: "maintenance-plans", label: "Maintenance plans", icon: "◷", perm: "maintenance.view", keywords: "preventive pm schedule interval" }]),
      sec("9.5", "Maintenance Work Orders", [{ href: "maintenance-orders", label: "Maintenance work orders", icon: "≡", perm: "maintenance.view", keywords: "breakdown notification repair corrective" }]),
      sec("9.6", "Spare Parts Management", [{ href: "spare-parts", label: "Spare parts register", icon: "⚙", perm: "maintenance.view", module: "PM", keywords: "spares bearing reorder issued" }]),
      sec("9.7", "Calibration Management", [{ href: "gauges", label: "Instrument calibration", icon: "⊘", perm: "quality.view", module: "QM", alias: true, keywords: "calibration due certificate" }]),
      sec("9.8", "Downtime & Maintenance Cost", [{ href: "maintenance-costs", label: "Maintenance cost to ledger", icon: "⚒", perm: "journal.view", keywords: "maintenance work order cost labour outside service settlement journal" }]),
      sec("9.9", "Maintenance Reports", [{ href: "maintenance-history", label: "Maintenance reports", icon: "▤", perm: "maintenance.view", module: "PM", keywords: "work order history downtime cost breakdown" }]),
    ],
    planned: [{ label: "Counter-based (running hours) maintenance", note: "needs machine counters; none are connected" }],
  }),
  mod({
    num: "10", code: "HR", name: "HRMS", icon: "☻", summary: "Employees, recruitment, leave and attendance, shifts, timesheets, performance, payroll, statutory returns, training and ESS.",
    sections: [
      sec("", "Overview", [{ href: "hr-overview", label: "HRMS dashboard", icon: "◧", perm: "hr.view", keywords: "headcount attrition joiners exits on leave hr reports" }]),
      sec("10.1", "Employee Master", [{ href: "employees", label: "Employees", icon: "☻", perm: "hr.view", keywords: "staff departments designations" }]),
      sec("10.2", "Recruitment & Hiring", [{ href: "recruitment", label: "Recruitment & hiring", icon: "✎", perm: "hr.view", keywords: "job requisition candidate interview offer hire applicant" }]),
      sec("10.3", "Leave & Attendance", [{ href: "attendance", label: "Leave & attendance", icon: "◷", perm: "hr.view" }]),
      sec("10.4", "Shifts & Roster", [{ href: "shifts", label: "Shifts & roster", icon: "◷", perm: "hr.view", keywords: "shift roster rota night" }]),
      sec("10.5", "Timesheets", [{ href: "timesheets", label: "Timesheets", icon: "≡", perm: "hr.view", keywords: "hours project booking" }]),
      sec("10.6", "Payroll", [
        { href: "payroll", label: "Payroll", icon: "₹", perm: "payroll.view", keywords: "salary payslip" },
        { href: "statutory-returns", label: "PF / ESI returns", icon: "⇪", perm: "payroll.view", keywords: "pf ecr epfo esi esic challan statutory return uan" },
        { href: "provisions", label: "Provisions", icon: "Σ", perm: "payroll.view", keywords: "gratuity bonus leave encashment" },
        { href: "final-settlements", label: "Full & final", icon: "⇥", perm: "payroll.view" },
      ]),
      sec("10.7", "Performance & KPIs", [{ href: "performance", label: "Performance & KPIs", icon: "★", perm: "hr.view", keywords: "appraisal goal kpi review rating development plan" }]),
      sec("10.8", "Training", [{ href: "training", label: "Training", icon: "✓", perm: "hr.view", keywords: "course certificate certification skill" }]),
      sec("10.9", "Employee Self-Service", [{ href: "ess", label: "Employee self-service", icon: "☺", perm: "company.view", keywords: "ess my profile my payslips my leave my claims self assessment" }]),
    ],
  }),
  mod({
    num: "11", code: "CRM", name: "CRM", icon: "★", summary: "Leads, sales pipeline, campaigns, customer 360, service tickets and AMC.",
    sections: [
      sec("", "Overview", [{ href: "crm/overview", label: "CRM dashboard", icon: "◧", perm: "sales.view", module: "CRM", keywords: "win rate funnel follow up activities crm reports" }]),
      sec("11.1", "Leads & Opportunities", [{ href: "crm", label: "CRM leads", icon: "★", perm: "sales.view", keywords: "opportunity pipeline enquiry" }]),
      sec("11.2", "Sales Pipeline", [{ href: "crm/pipeline", label: "Sales pipeline", icon: "◫", perm: "sales.view", keywords: "pipeline board forecast conversion lost deals" }]),
      sec("11.3", "Campaigns & ROI", [{ href: "crm/campaigns", label: "Campaigns & ROI", icon: "✦", perm: "sales.view", keywords: "campaign marketing audience budget roi" }]),
      sec("11.4", "Service & AMC", [
        { href: "service-tickets", label: "Service & AMC", icon: "⚒", perm: "sales.view", keywords: "complaint warranty" },
        { href: "service-contracts", label: "Service contracts", icon: "▤", perm: "sales.view", keywords: "amc warranty renewal expiry" },
      ]),
      sec("11.5", "Accounts & Contacts", [{ href: "crm/accounts", label: "Accounts & contacts", icon: "☏", perm: "customers.view", keywords: "contact person customer activity call meeting visit follow up account" }]),
    ],
    planned: [{ label: "Field technician scheduling" }],
  }),
  mod({
    num: "12", code: "PS", name: "Project Management", icon: "◫", summary: "Projects, WBS, tasks, risks, milestones, timesheets and project costing.",
    sections: [
      sec("", "Overview", [{ href: "projects/overview", label: "Project dashboard", icon: "◧", perm: "reports.view", module: "PS", keywords: "gantt timeline at risk overdue milestones project reports" }]),
      sec("12.1", "Projects & Costing", [{ href: "projects", label: "Projects & costing", icon: "◫", perm: "reports.view", keywords: "wbs work breakdown milestone tasks risks profitability" }]),
      sec("12.2", "Project Timesheets", [{ href: "timesheets", label: "Project timesheets", icon: "≡", perm: "hr.view", alias: true, keywords: "hours resource" }]),
      sec("12.3", "Resource Allocation", [{ href: "projects/resources", label: "Resource allocation", icon: "☷", perm: "reports.view", keywords: "allocate people capacity load utilisation team staffing" }]),
    ],
  }),
  mod({
    num: "13", code: "PLM", name: "Product Lifecycle (PLM)", icon: "⌬", summary: "Product versions, CAD drawings and engineering change control.",
    sections: [
      sec("13.1", "Engineering Changes", [
        { href: "plm/change-requests", label: "Change requests (ECR)", icon: "⚑", perm: "inventory.view", keywords: "ecr change request problem improvement" },
        { href: "engineering-changes", label: "Change orders (ECO)", icon: "⌬", perm: "inventory.view", keywords: "eco ecn change order revision approval" },
      ]),
      sec("13.2", "BOM Versions", [{ href: "boms", label: "BOM versions", icon: "⊞", perm: "inventory.view", module: "PP", alias: true, keywords: "revision history change control" }]),
      sec("13.3", "Drawings & CAD Specs", [{ href: "engineering-drawings", label: "Drawings & CAD specs", icon: "◰", perm: "documents.view", keywords: "cad drawing specification revision blueprint design plm" }]),
      sec("13.4", "Product Designs", [{ href: "plm/designs", label: "Product designs", icon: "◇", perm: "inventory.view", keywords: "design record revision release specification product lifecycle" }]),
    ],
  }),
  mod({
    num: "14", code: "EHS", name: "EHS (Health & Safety)", icon: "⛑", summary: "Incidents, permits to work, safety inspections and environmental monitoring.",
    sections: [
      sec("", "Overview", [{ href: "ehs", label: "EHS overview", icon: "◧", perm: "ehs.view", keywords: "ltifr lost time injury frequency safety kpi" }]),
      sec("14.1", "Incidents", [{ href: "ehs/incidents", label: "Incidents", icon: "⚠", perm: "ehs.view", keywords: "accident injury near miss spill fire investigation root cause" }]),
      sec("14.2", "EHS Actions", [{ href: "ehs/actions", label: "EHS actions", icon: "✓", perm: "ehs.view", keywords: "corrective action capa overdue" }]),
      sec("14.3", "Permits to Work", [{ href: "ehs/permits", label: "Permits to work", icon: "⚿", perm: "ehs.view", keywords: "ptw hot work confined space height electrical isolation" }]),
      sec("14.4", "Safety Inspections", [{ href: "ehs/inspections", label: "Safety inspections", icon: "☑", perm: "ehs.view", keywords: "checklist audit walk-through fire safety" }]),
      sec("14.5", "Environmental Monitoring", [{ href: "ehs/environment", label: "Environmental monitoring", icon: "♲", perm: "ehs.view", keywords: "emission effluent etp stack noise waste energy readings exceedance pollution" }]),
      sec("14.6", "Risk Assessment (HIRA)", [{ href: "ehs/risk-assessments", label: "Risk assessment (HIRA)", icon: "◬", perm: "ehs.view", keywords: "hira hazard risk likelihood severity controls jsa" }]),
      sec("14.7", "Safety Training", [{ href: "ehs/training", label: "Safety training", icon: "✓", perm: "ehs.view", keywords: "safety training compliance expired certificate induction" }]),
    ],
    planned: [
      { label: "PPE issue register" },
      { label: "Sensor-based environmental readings", note: "only from connected meters, never simulated" },
    ],
  }),
  mod({
    num: "15", code: "TM", name: "Logistics & Transport", icon: "⛟", summary: "Shipments, fleet vehicles, route trip sheets, carriers and freight performance.",
    sections: [
      sec("15.1", "Shipments & POD", [{ href: "shipments", label: "Shipments & POD", icon: "⛟", perm: "sales.view", keywords: "transport order lr lorry vehicle proof of delivery freight" }]),
      sec("15.2", "Vehicle Master", [{ href: "vehicles", label: "Vehicle master", icon: "⛟", perm: "sales.view", keywords: "fleet truck permit insurance fitness driver compliance" }]),
      sec("15.3", "Route & Trip Sheets", [{ href: "trips", label: "Route & trip sheets", icon: "⇢", perm: "sales.view", keywords: "trip sheet route stops odometer fuel toll dispatch" }]),
      sec("15.4", "Carriers", [{ href: "carriers", label: "Carriers", icon: "⚑", perm: "sales.view", keywords: "transporter courier" }]),
      sec("15.5", "Carrier Performance", [{ href: "transport-report", label: "Carrier performance", icon: "◔", perm: "sales.view", keywords: "freight on time transit" }]),
      sec("15.6", "Dispatch Planning", [{ href: "dispatch-board", label: "Dispatch planning", icon: "▦", perm: "sales.view", keywords: "dispatch board plan loads awaiting shipment schedule" }]),
      sec("15.7", "Freight & Transport Cost", [{ href: "freight-cost", label: "Freight & transport cost", icon: "₹", perm: "sales.view", keywords: "freight cost fuel toll per km transport expense" }]),
    ],
  }),
  mod({
    num: "16", code: "RPT", name: "Reports & Analytics", icon: "☰", summary: "Every report in one place — financial, purchase, sales, inventory, manufacturing, HR/operations, custom report builder, scheduled reports and AI assistant.",
    sections: [
      sec("16.1", "Report Centre", [{ href: "reports", label: "Report centre", icon: "☰", keywords: "all reports list catalogue" }]),
      sec("16.2", "Report Categories", [
        { href: "reports?cat=finance", label: "Financial reports", icon: "₹", perm: ["reports.view", "accounts.view", "assets.view"], keywords: "profit loss balance sheet trial balance general ledger cash flow budget tax gst tds ratios consolidation" },
        { href: "reports?cat=purchase", label: "Purchase reports", icon: "▣", perm: "purchase.view", keywords: "purchase register po variance supplier ledger aging evaluation scorecard grni" },
        { href: "reports?cat=sales", label: "Sales reports", icon: "↗", perm: "sales.view", keywords: "sales register margin customer returns ledger receivables aging pending orders" },
        { href: "reports?cat=inventory", label: "Inventory reports", icon: "▦", perm: "inventory.view", keywords: "stock register movement ledger valuation batch expiry serials slow moving bins" },
        { href: "reports?cat=manufacturing", label: "Production & quality reports", icon: "⚒", perm: ["reports.view", "quality.view", "inventory.view"], keywords: "production yield wip scrap standard cost variance batch genealogy rejection rate" },
        { href: "reports?cat=operations", label: "HR, maintenance & transport", icon: "⛟", perm: ["reports.view", "hr.view", "maintenance.view", "sales.view"], keywords: "statutory returns payroll maintenance history spare parts carrier performance freight cost" },
      ]),
      sec("16.3", "Report Builder", [{ href: "reports/builder", label: "Report builder", icon: "⊞", perm: "reports.view", keywords: "custom report saved reports export csv pdf analytics" }]),
      sec("16.4", "Scheduled Reports", [{ href: "reports/schedules", label: "Scheduled reports", icon: "◷", perm: "reports.view", keywords: "scheduled email report csv daily weekly monthly" }]),
      sec("16.5", "Business Assistant", [{ href: "assistant", label: "Business assistant", icon: "✦", perm: "company.view", keywords: "ask question ai help chat ocr invoice" }]),
      sec("16.6", "All Modules", [{ href: "modules", label: "All modules", icon: "▦", keywords: "launcher apps menu" }]),
    ],
  }),
  mod({
    num: "17", code: "ADM", name: "Administration", icon: "⚙", summary: "Company setup, users and roles, SoD audit, approvals, data exchange, webhooks, audit and system health.",
    sections: [
      sec("17.1", "Company Setup", [{ href: "settings", label: "Company setup", icon: "⚙", perm: "company.view", keywords: "branches financial year number series" }]),
      sec("17.2", "Users & Roles", [
        { href: "users", label: "Users & roles", icon: "👥", perm: "users.view", keywords: "permissions rbac" },
        { href: "sod-audit", label: "Segregation of duties", icon: "⚖", perm: ["users.view", "audit.view"], keywords: "sod conflict role separation maker checker security audit" },
      ]),
      sec("17.3", "Approval Workflows", [{ href: "workflows", label: "Approval workflows", icon: "⇶", perm: "company.view", keywords: "approval matrix" }]),
      sec("17.4", "Data Import & Exchange", [
        { href: "import", label: "Bulk CSV import", icon: "⇪", perm: ["items.manage", "customers.manage", "suppliers.manage", "accounts.manage"] },
        { href: "tally-xml", label: "Tally import & export", icon: "⇆", perm: ["reports.view", "items.manage", "customers.manage"] },
      ]),
      sec("17.5", "Audit Log", [{ href: "audit", label: "Audit log", icon: "⌚", perm: "audit.view" }]),
      sec("17.6", "Module Switches", [{ href: "module-switches", label: "Module switches", icon: "⏻", perm: "company.view", keywords: "enable disable modules" }]),
      sec("17.7", "System Health", [{ href: "system-health", label: "System health", icon: "♥", perm: "company.manage", keywords: "backup status database migrations monitoring" }]),
      sec("17.8", "Notification Templates", [{ href: "admin/notification-templates", label: "Notification templates", icon: "✉", perm: "company.view", keywords: "notification email wording message template alert" }]),
      sec("17.9", "Localization", [{ href: "admin/localization", label: "Localization", icon: "◷", perm: "company.view", keywords: "time zone date format number format language region" }]),
      sec("17.10", "Master Data Quality", [{ href: "admin/data-quality", label: "Master data quality", icon: "✓", perm: ["company.manage", "reports.view"], keywords: "governance duplicate gstin pan hsn cleanup data quality" }]),
      sec("17.11", "API & Integrations", [{ href: "admin/integrations", label: "API & integrations", icon: "⇌", perm: "company.manage", keywords: "api key integration token smtp webhook connect ai s3 gst" }]),
    ],
  }),
  mod({
    num: "18", code: "DMS", name: "Document Management", icon: "▤", summary: "Controlled document library, version control, check-out/in, approvals, expiry alerts and audit history.",
    sections: [
      sec("18.1", "Document Library", [{ href: "documents", label: "Document library", icon: "▤", perm: "documents.view", keywords: "dms controlled document version checkout approval expiry pdf" }]),
    ],
  }),
];

export function allowed(perm: Perm | undefined, has: (p: string) => boolean): boolean {
  if (!perm) return true;
  if (typeof perm === "string") return has(perm);
  return Array.isArray(perm) ? perm.some(has) : perm.all.every(has);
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

/** Modules with only the items this user may open and the company has switched on; modules with nothing open are dropped.
 * Sections keep their planned entries even when none of their pages is open, so the menu numbering stays readable. */
export function visibleModules(has: (p: string) => boolean, disabled: Set<string> = new Set()): ErpModule[] {
  return MODULES.map((m) => {
    const sections = m.sections.map((s) => ({ ...s, items: s.items.filter((i) => allowed(i.perm, has) && switchedOn(m, i, disabled)) }));
    return { ...m, sections, items: sections.flatMap((s) => s.items) };
  }).filter((m) => m.items.length > 0);
}

/** Longest catalogue href matching the current path, for breadcrumbs and active state. A page's home entry wins over its aliases. */
export function locate(path: string): { module: ErpModule; item: ModuleItem; section: ModuleSection } | null {
  let best: { module: ErpModule; item: ModuleItem; section: ModuleSection } | null = null;
  for (const m of MODULES) for (const s of m.sections) for (const i of s.items) {
    if (path === i.href || path.startsWith(i.href + "/")) {
      const better = !best || i.href.length > best.item.href.length || (i.href.length === best.item.href.length && best.item.alias && !i.alias);
      if (better) best = { module: m, item: i, section: s };
    }
  }
  return best;
}
