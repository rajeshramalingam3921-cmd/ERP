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
    public const string PurchaseView = "purchase.view";
    public const string PurchaseCreate = "purchase.create";
    public const string PurchaseApprove = "purchase.approve";
    public const string PurchaseReceive = "purchase.receive";
    public const string PurchaseInvoice = "purchase.invoice";
    public const string PaymentsCreate = "payments.create";
    public const string PaymentsApprove = "payments.approve";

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
        [PurchaseView] = "View requisitions, purchase orders, receipts, invoices and payments",
        [PurchaseCreate] = "Create and submit requisitions and purchase orders",
        [PurchaseApprove] = "Approve requisitions, purchase orders and invoice match exceptions",
        [PurchaseReceive] = "Post and cancel goods receipts (GRN)",
        [PurchaseInvoice] = "Enter, post and cancel supplier invoices",
        [PaymentsCreate] = "Create supplier payments",
        [PaymentsApprove] = "Approve and post supplier payments",
    };

    /// <summary>Template roles created with every company.</summary>
    public static readonly IReadOnlyDictionary<string, string[]> TemplateRoles = new Dictionary<string, string[]>
    {
        ["Administrator"] = All.Keys.ToArray(),
        ["Accountant"] = [CompanyView, AccountsView, AccountsManage, JournalView, JournalCreate, JournalPost, ReportsView,
            SuppliersView, SuppliersManage, PurchaseView, PurchaseInvoice, PaymentsCreate],
        ["Approver"] = [CompanyView, AccountsView, JournalView, JournalApprove, JournalReverse, ReportsView,
            SuppliersView, PurchaseView, PurchaseApprove, PaymentsApprove],
        ["Viewer"] = [CompanyView, AccountsView, JournalView, ReportsView, SuppliersView, PurchaseView],
        ["Purchaser"] = [CompanyView, AccountsView, SuppliersView, SuppliersManage, PurchaseView, PurchaseCreate],
        ["Storekeeper"] = [CompanyView, SuppliersView, PurchaseView, PurchaseReceive],
    };
}
