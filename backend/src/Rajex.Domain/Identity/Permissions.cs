namespace Rajex.Domain.Identity;

/// <summary>Catalogue of permission codes. Authorization is always checked on the server.</summary>
public static class Permissions
{
    public const string CompanyView = "company.view";
    public const string CompanyManage = "company.manage";
    public const string FinancialYearManage = "fy.manage";
    public const string PeriodClose = "period.close";
    public const string UsersView = "users.view";
    public const string UsersManage = "users.manage";
    public const string RolesManage = "roles.manage";
    public const string AccountsView = "accounts.view";
    public const string AccountsManage = "accounts.manage";
    public const string JournalView = "journal.view";
    public const string JournalCreate = "journal.create";
    public const string JournalApprove = "journal.approve";
    public const string JournalPost = "journal.post";
    public const string JournalReverse = "journal.reverse";
    public const string ReportsView = "reports.view";
    public const string AuditView = "audit.view";
    public const string SuppliersView = "suppliers.view";
    public const string SuppliersManage = "suppliers.manage";
    public const string SuppliersBank = "suppliers.bank";
    public const string PurchaseView = "purchase.view";
    public const string PurchaseCreate = "purchase.create";
    public const string PurchaseApprove = "purchase.approve";
    public const string PurchaseReceive = "purchase.receive";
    public const string PurchaseInvoice = "purchase.invoice";
    public const string PaymentsCreate = "payments.create";
    public const string PaymentsApprove = "payments.approve";
    public const string CustomersView = "customers.view";
    public const string CustomersManage = "customers.manage";
    public const string SalesView = "sales.view";
    public const string SalesCreate = "sales.create";
    public const string SalesApprove = "sales.approve";
    public const string SalesDeliver = "sales.deliver";
    public const string SalesInvoice = "sales.invoice";
    public const string ReceiptsCreate = "receipts.create";
    public const string InventoryView = "inventory.view";
    public const string ItemsManage = "items.manage";
    public const string InventoryAdjust = "inventory.adjust";
    public const string InventoryApprove = "inventory.approve";
    public const string InventoryTransfer = "inventory.transfer";
    public const string ShopFloorManage = "shopfloor.manage";
    public const string QualityView = "quality.view";
    public const string QualityManage = "quality.manage";
    public const string MaintenanceView = "maintenance.view";
    public const string MaintenanceManage = "maintenance.manage";
    public const string PlmManage = "plm.manage";
    public const string PlmApprove = "plm.approve";
    public const string TaxView = "tax.view";
    public const string TaxManage = "tax.manage";
    public const string TdsDeposit = "tds.deposit";
    public const string HrView = "hr.view";
    public const string HrManage = "hr.manage";
    public const string HrPersonal = "hr.personal";
    public const string HrAttendance = "hr.attendance";
    public const string HrApprove = "hr.approve";
    public const string PayrollView = "payroll.view";
    public const string PayrollManage = "payroll.manage";
    public const string PayrollApprove = "payroll.approve";
    public const string AssetsView = "assets.view";
    public const string AssetsManage = "assets.manage";
    public const string AssetsApprove = "assets.approve";
    public const string BudgetView = "budget.view";
    public const string BudgetManage = "budget.manage";
    public const string BudgetApprove = "budget.approve";
    public const string BankView = "bank.view";
    public const string BankReconcile = "bank.reconcile";

    public static readonly IReadOnlyDictionary<string, string> All = new Dictionary<string, string>
    {
        [CompanyView] = "View company, branches and settings",
        [CompanyManage] = "Edit company settings, branches and departments",
        [FinancialYearManage] = "Create financial years",
        [PeriodClose] = "Close and reopen accounting periods",
        [UsersView] = "View users",
        [UsersManage] = "Create, deactivate and assign users",
        [RolesManage] = "Create roles and change permissions",
        [AccountsView] = "View chart of accounts and cost centres",
        [AccountsManage] = "Create and edit accounts and cost centres",
        [JournalView] = "View journals",
        [JournalCreate] = "Create, edit and submit draft journals",
        [JournalApprove] = "Approve or reject submitted journals (maker-checker)",
        [JournalPost] = "Post journals directly when approval is not required",
        [JournalReverse] = "Reverse posted journals",
        [ReportsView] = "View financial reports and dashboard",
        [AuditView] = "View audit logs",
        [SuppliersView] = "View suppliers and supplier ledgers",
        [SuppliersManage] = "Create and edit suppliers",
        [SuppliersBank] = "See suppliers' full bank account numbers and request bank-account changes (a payment approver approves them)",
        [PurchaseView] = "View requisitions, purchase orders, receipts, invoices and payments",
        [PurchaseCreate] = "Create and submit requisitions and purchase orders",
        [PurchaseApprove] = "Approve requisitions, purchase orders and invoice match exceptions",
        [PurchaseReceive] = "Post and cancel goods receipts (GRN)",
        [PurchaseInvoice] = "Enter, post and cancel supplier invoices",
        [PaymentsCreate] = "Create supplier payments",
        [PaymentsApprove] = "Approve and post supplier payments",
        [CustomersView] = "View customers, salespersons and customer ledgers",
        [CustomersManage] = "Create and edit customers, credit limits and salespersons",
        [SalesView] = "View quotations, sales orders, deliveries, invoices, receipts and notes",
        [SalesCreate] = "Create and submit quotations and sales orders",
        [SalesApprove] = "Approve sales orders, credit-limit overrides and credit notes; cancel posted sales documents",
        [SalesDeliver] = "Create, dispatch and confirm deliveries",
        [SalesInvoice] = "Create and post sales invoices, credit notes and debit notes",
        [ReceiptsCreate] = "Record and post customer receipts",
        [InventoryView] = "View items, warehouses, stock balances and inventory reports",
        [ItemsManage] = "Create and edit items, categories, units and warehouses",
        [InventoryAdjust] = "Create stock adjustments, opening stock and physical counts",
        [InventoryApprove] = "Approve stock adjustments and cancel posted adjustments and transfers",
        [InventoryTransfer] = "Transfer stock between warehouses",
        [ShopFloorManage] = "Maintain work centres and routings, and record production confirmations and downtime",
        [QualityView] = "View inspection lots, non-conformances, CAPA and calibration",
        [QualityManage] = "Record inspections and decisions, raise and close non-conformances, record calibrations",
        [MaintenanceView] = "View equipment, maintenance plans and work orders",
        [MaintenanceManage] = "Maintain equipment and plans, and raise, work and close maintenance work orders",
        [PlmManage] = "Raise, submit and implement engineering changes to BOMs, and put BOMs under change control",
        [PlmApprove] = "Approve or reject engineering changes raised by others",
        [TaxView] = "View tax configuration, GST and TDS registers and reports",
        [TaxManage] = "Configure GST rate slabs, TDS sections and tax settings",
        [TdsDeposit] = "Record TDS challans (deposits of tax deducted)",
        [HrView] = "View the employee directory, designations and employment history",
        [HrManage] = "Create and edit employees and designations; record exits and reinstatements",
        [HrPersonal] = "View and edit employees' personal, statutory-ID and bank details",
        [HrAttendance] = "Mark attendance, record leave applications and allocate leave",
        [HrApprove] = "Approve or reject leave; lock and unlock attendance months",
        [PayrollView] = "View pay components, employees' salary structures and payroll",
        [PayrollManage] = "Set up pay components and salary structures; prepare payroll, advances and reimbursements; record salary payments",
        [PayrollApprove] = "Approve payroll runs, employee advances and reimbursements; cancel approved payroll",
        [AssetsView] = "View fixed assets, categories, depreciation and asset reports",
        [AssetsManage] = "Register assets and categories; request capitalisation, transfers, impairment, disposal and revisions; prepare depreciation",
        [AssetsApprove] = "Approve asset transactions and post or reverse depreciation",
        [BudgetView] = "View budgets and budget-versus-actual reports",
        [BudgetManage] = "Prepare budgets and their revisions and submit them for approval",
        [BudgetApprove] = "Approve or reject submitted budgets",
        [BankView] = "View bank statements and bank reconciliation",
        [BankReconcile] = "Import bank statements and match them with the bank ledgers",
    };

    /// <summary>Template roles created with every company.</summary>
    public static readonly IReadOnlyDictionary<string, string[]> TemplateRoles = new Dictionary<string, string[]>
    {
        ["Administrator"] = All.Keys.ToArray(),
        ["Accountant"] = [CompanyView, AccountsView, AccountsManage, JournalView, JournalCreate, JournalPost, ReportsView,
            SuppliersView, SuppliersManage, SuppliersBank, PurchaseView, PurchaseInvoice, PaymentsCreate,
            CustomersView, CustomersManage, SalesView, SalesInvoice, ReceiptsCreate, InventoryView, TaxView, TdsDeposit, BudgetView, BudgetManage, BankView, BankReconcile],
        ["Approver"] = [CompanyView, AccountsView, JournalView, JournalApprove, JournalReverse, ReportsView,
            SuppliersView, PurchaseView, PurchaseApprove, PaymentsApprove, CustomersView, SalesView, SalesApprove, InventoryView, InventoryApprove, TaxView, BudgetView, BudgetApprove, BankView],
        ["Viewer"] = [CompanyView, AccountsView, JournalView, ReportsView, SuppliersView, PurchaseView, CustomersView, SalesView, InventoryView, TaxView, BudgetView, BankView, QualityView, MaintenanceView],
        ["Purchaser"] = [CompanyView, AccountsView, SuppliersView, SuppliersManage, PurchaseView, PurchaseCreate, InventoryView],
        ["Storekeeper"] = [CompanyView, SuppliersView, PurchaseView, PurchaseReceive, InventoryView, ItemsManage, InventoryAdjust, InventoryTransfer],
        ["Sales"] = [CompanyView, AccountsView, CustomersView, CustomersManage, SalesView, SalesCreate, InventoryView],
        ["Dispatcher"] = [CompanyView, CustomersView, SalesView, SalesDeliver, InventoryView],
        ["HR"] = [CompanyView, HrView, HrManage, HrPersonal, HrAttendance, HrApprove],
        ["Payroll"] = [CompanyView, AccountsView, HrView, PayrollView, PayrollManage],
        ["Payroll approver"] = [CompanyView, AccountsView, HrView, PayrollView, PayrollApprove],
        ["Asset manager"] = [CompanyView, AccountsView, SuppliersView, CustomersView, HrView, AssetsView, AssetsManage],
        ["Asset approver"] = [CompanyView, AccountsView, AssetsView, AssetsApprove],
        ["Production"] = [CompanyView, InventoryView, ShopFloorManage, QualityView, MaintenanceView],
        ["Quality"] = [CompanyView, InventoryView, SuppliersView, PurchaseView, QualityView, QualityManage],
        ["Maintenance"] = [CompanyView, InventoryView, AssetsView, MaintenanceView, MaintenanceManage],
        ["Engineering"] = [CompanyView, InventoryView, PlmManage, PlmApprove],
    };
}
