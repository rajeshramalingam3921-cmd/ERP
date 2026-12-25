using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Assets;
using Rajex.Domain.Hr;
using Rajex.Domain.Identity;
using Rajex.Domain.Inventory;
using Rajex.Domain.Manufacturing;
using Rajex.Domain.Purchasing;
using Rajex.Domain.Sales;
using Rajex.Domain.Tax;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services;

public record ApprovalCount(string Kind, string Label, int Count);

/// <summary>
/// How many documents of each kind wait for a decision. The dashboard and the approvals inbox both count here, so a kind that is
/// added is seen in both.
/// </summary>
public static class PendingApprovalCounts
{
    /// <summary>Counts for the kinds the user may approve, in the user's branches, without the kinds in <paramref name="except"/>.
    /// Company-wide queues (supplier bank accounts, standard costs, year-end closings, payroll and depreciation runs) are counted only without a branch filter.</summary>
    public static async Task<List<ApprovalCount>> ListAsync(RajexDbContext db, Actor actor, IReadOnlyCollection<Guid>? br, Guid? branchId,
        IReadOnlySet<string> disabled, IReadOnlySet<string>? except = null, CancellationToken ct = default)
    {
        var c = actor.CompanyId;
        var list = new List<ApprovalCount>();
        async Task Add(string permission, string kind, string label, Func<Task<int>> count)
        {
            if (actor.Has(permission) && except?.Contains(kind) != true) list.Add(new ApprovalCount(kind, label, await count()));
        }

        await Add(Permissions.JournalApprove, "journals", "Journals", () =>
            db.Journals.CountAsync(x => x.CompanyId == c && x.Status == JournalStatus.PendingApproval && (br == null || br.Contains(x.BranchId)), ct));
        await Add(Permissions.PurchaseApprove, "purchase-requisitions", "Purchase requisitions", () =>
            db.PurchaseRequisitions.CountAsync(x => x.CompanyId == c && x.Status == RequisitionStatus.PendingApproval && (br == null || br.Contains(x.BranchId)), ct));
        await Add(Permissions.PurchaseApprove, "purchase-orders", "Purchase orders", () =>
            db.PurchaseOrders.CountAsync(x => x.CompanyId == c && x.Status == PurchaseOrderStatus.PendingApproval && (br == null || br.Contains(x.BranchId)), ct));
        await Add(Permissions.PurchaseApprove, "po-amendments", "Purchase order amendments", () =>
            (from a in db.PurchaseOrderAmendments join po in db.PurchaseOrders on a.PurchaseOrderId equals po.Id
             where a.CompanyId == c && a.Status == PurchaseOrderAmendmentStatus.PendingApproval && (br == null || br.Contains(po.BranchId)) select a).CountAsync(ct));
        await Add(Permissions.PurchaseApprove, "supplier-invoices", "Supplier bills (match exceptions)", () =>
            db.SupplierInvoices.CountAsync(x => x.CompanyId == c && x.Status == SupplierInvoiceStatus.PendingApproval && (br == null || br.Contains(x.BranchId)), ct));
        await Add(Permissions.PaymentsApprove, "supplier-payments", "Supplier payments", () =>
            db.SupplierPayments.CountAsync(x => x.CompanyId == c && x.Status == PaymentStatus.PendingApproval && (br == null || br.Contains(x.BranchId)), ct));
        await Add(Permissions.PaymentsApprove, "payment-proposals", "Payment proposals", () =>
            db.PaymentProposals.CountAsync(x => x.CompanyId == c && x.Status == PaymentProposalStatus.PendingApproval && (br == null || br.Contains(x.BranchId)), ct));
        await Add(Permissions.PaymentsApprove, "tds-challans", "TDS challans", () =>
            db.TdsChallans.CountAsync(x => x.CompanyId == c && x.Status == TdsChallanStatus.PendingApproval && (br == null || br.Contains(x.BranchId)), ct));
        await Add(Permissions.SalesApprove, "sales-orders", "Sales orders", () =>
            db.SalesOrders.CountAsync(x => x.CompanyId == c && x.Status == SalesOrderStatus.PendingApproval && (br == null || br.Contains(x.BranchId)), ct));
        await Add(Permissions.SalesApprove, "sales-invoices", "Sales invoices (credit limit)", () =>
            db.SalesInvoices.CountAsync(x => x.CompanyId == c && x.Status == SalesInvoiceStatus.PendingApproval && (br == null || br.Contains(x.BranchId)), ct));
        await Add(Permissions.SalesApprove, "customer-notes", "Credit and debit notes", () =>
            db.CustomerNotes.CountAsync(x => x.CompanyId == c && x.Status == NoteStatus.PendingApproval && (br == null || br.Contains(x.BranchId)), ct));
        await Add(Permissions.PurchaseApprove, "supplier-debit-notes", "Supplier debit notes", () =>
            db.SupplierDebitNotes.CountAsync(x => x.CompanyId == c && x.Status == DebitNoteStatus.PendingApproval && (br == null || br.Contains(x.BranchId)), ct));
        await Add(Permissions.PaymentsApprove, "contra-vouchers", "Contra vouchers", () =>
            db.ContraVouchers.CountAsync(x => x.CompanyId == c && x.Status == Rajex.Domain.Banking.ContraStatus.PendingApproval && (br == null || br.Contains(x.BranchId)), ct));
        await Add(Permissions.PaymentsApprove, "customer-refunds", "Customer refunds", () =>
            db.CustomerRefunds.CountAsync(x => x.CompanyId == c && x.Status == RefundStatus.PendingApproval && (br == null || br.Contains(x.BranchId)), ct));
        await Add(Permissions.InventoryApprove, "stock-adjustments", "Stock adjustments", () =>
            db.StockAdjustments.CountAsync(x => x.CompanyId == c && x.Status == StockAdjustmentStatus.PendingApproval && (br == null || br.Contains(x.BranchId)), ct));
        if (!disabled.Contains("PLM"))
        {
            await Add(Permissions.PlmApprove, "engineering-changes", "Engineering changes", () =>
                db.EngineeringChanges.CountAsync(x => x.CompanyId == c && x.Status == EngineeringChangeStatus.Submitted && (br == null || br.Contains(x.BranchId)), ct));
        }
        await Add(Permissions.HrApprove, "leave", "Leave applications", () =>
            (from l in db.LeaveApplications join e in db.Employees on l.EmployeeId equals e.Id
             where l.CompanyId == c && l.Status == LeaveStatus.Pending && (br == null || br.Contains(e.BranchId)) select l).CountAsync(ct));
        await Add(Permissions.PayrollApprove, "advances", "Employee advances", () =>
            db.EmployeeAdvances.CountAsync(x => x.CompanyId == c && x.Status == AdvanceStatus.Pending && (br == null || br.Contains(x.BranchId)), ct));
        await Add(Permissions.PayrollApprove, "reimbursements", "Reimbursement claims", () =>
            (from r in db.Reimbursements join e in db.Employees on r.EmployeeId equals e.Id
             where r.CompanyId == c && r.Status == ReimbursementStatus.Pending && (br == null || br.Contains(e.BranchId)) select r).CountAsync(ct));
        await Add(Permissions.AssetsApprove, "asset-transactions", "Asset transactions", () =>
            (from t in db.AssetTransactions join a in db.FixedAssets on t.AssetId equals a.Id
             where t.CompanyId == c && t.Status == AssetTransactionStatus.Pending && (br == null || br.Contains(a.BranchId)) select t).CountAsync(ct));
        await Add(Permissions.BudgetApprove, "budgets", "Budgets", () =>
            db.Budgets.CountAsync(x => x.CompanyId == c && x.Status == Rajex.Domain.Planning.BudgetStatus.PendingApproval
                                       && (br == null || (x.BranchId != null && br.Contains(x.BranchId.Value))), ct));
        if (branchId is null)
        {
            await Add(Permissions.PaymentsApprove, "supplier-banks", "Supplier bank accounts", () =>
                db.SupplierBankAccounts.CountAsync(x => x.CompanyId == c && x.Status == SupplierBankStatus.Pending, ct));
            await Add(Permissions.InventoryApprove, "standard-costs", "Standard costs to release", () =>
                db.StandardCosts.CountAsync(x => x.CompanyId == c && x.Status == StandardCostStatus.Draft, ct));
        }
        if (branchId is null && actor.BranchScope is null)
        {
            await Add(Permissions.JournalApprove, "year-end", "Year-end closings", () =>
                db.YearEndClosings.CountAsync(x => x.CompanyId == c && x.Status == YearEndClosingStatus.PendingApproval, ct));
            await Add(Permissions.PayrollApprove, "payroll", "Payroll runs", () =>
                db.PayrollRuns.CountAsync(x => x.CompanyId == c && x.Status == PayrollRunStatus.PendingApproval, ct));
            await Add(Permissions.AssetsApprove, "depreciation", "Depreciation runs to post", () =>
                db.DepreciationRuns.CountAsync(x => x.CompanyId == c && x.Status == DepreciationRunStatus.Draft, ct));
        }
        return list;
    }
}
