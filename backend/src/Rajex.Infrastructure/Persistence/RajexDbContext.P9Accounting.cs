using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Banking;
using Rajex.Domain.Inventory;
using Rajex.Domain.Organization;
using Rajex.Domain.Purchasing;
using Rajex.Domain.Sales;

namespace Rajex.Infrastructure.Persistence;

/// <summary>Phase 9 accounting documents: supplier debit notes, supplier quotations, contra vouchers and customer refunds.</summary>
public partial class RajexDbContext
{
    public DbSet<SupplierDebitNote> SupplierDebitNotes => Set<SupplierDebitNote>();
    public DbSet<SupplierDebitNoteLine> SupplierDebitNoteLines => Set<SupplierDebitNoteLine>();
    public DbSet<SupplierQuotation> SupplierQuotations => Set<SupplierQuotation>();
    public DbSet<SupplierQuotationLine> SupplierQuotationLines => Set<SupplierQuotationLine>();
    public DbSet<ContraVoucher> ContraVouchers => Set<ContraVoucher>();
    public DbSet<CustomerRefund> CustomerRefunds => Set<CustomerRefund>();

    private static void ConfigureP9Accounting(ModelBuilder m)
    {
        m.Entity<SupplierDebitNote>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.IdempotencyKey }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.SupplierInvoiceId });
            e.HasIndex(x => new { x.CompanyId, x.SupplierId, x.Status });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Supplier>().WithMany().HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<SupplierInvoice>().WithMany().HasForeignKey(x => x.SupplierInvoiceId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Journal>().WithMany().HasForeignKey(x => x.JournalId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Number).HasMaxLength(60);
            e.Property(x => x.Notes).HasMaxLength(1000);
            e.Property(x => x.RejectionReason).HasMaxLength(500);
            e.Property(x => x.IdempotencyKey).HasMaxLength(100);
            e.Property(x => x.Version).IsRowVersion();
            e.Property(x => x.Reason).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.ReasonText).HasMaxLength(500);
            e.Ignore(x => x.PayableAmount);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.NoteId).OnDelete(DeleteBehavior.Cascade);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_supplier_debit_notes_total", "total_amount = taxable_amount + cgst + sgst + igst AND total_amount >= 0");
                t.HasCheckConstraint("ck_supplier_debit_notes_tds", "tds_amount >= 0 AND tds_base >= 0 AND tds_amount <= total_amount");
            });
        });
        m.Entity<SupplierDebitNoteLine>(e =>
        {
            e.Property(x => x.SerialNos).HasDefaultValueSql(EmptyTextArray);
        });
        m.Entity<SupplierDebitNoteLine>(e =>
        {
            e.HasIndex(x => new { x.NoteId, x.LineNo }).IsUnique();
            e.HasIndex(x => x.SupplierInvoiceLineId);
            e.HasOne<SupplierInvoiceLine>().WithMany().HasForeignKey(x => x.SupplierInvoiceLineId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<GoodsReceiptLine>().WithMany().HasForeignKey(x => x.GoodsReceiptLineId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Description).HasMaxLength(500);
            e.Property(x => x.Quantity).HasPrecision(18, 3);
            e.Property(x => x.Rate).HasPrecision(18, 4);
            e.Property(x => x.GstRate).HasPrecision(5, 2);
            e.ToTable(t => t.HasCheckConstraint("ck_supplier_debit_note_lines", "quantity > 0 AND rate >= 0 AND gst_rate BETWEEN 0 AND 100 AND cost_value >= 0"));
        });

        m.Entity<SupplierQuotation>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.IdempotencyKey }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.RequisitionId });
            // At most one winning quotation per requisition.
            e.HasIndex(x => x.RequisitionId).IsUnique().HasFilter("status = 'Selected'").HasDatabaseName("ix_supplier_quotations_one_selected");
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Supplier>().WithMany().HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<PurchaseRequisition>().WithMany().HasForeignKey(x => x.RequisitionId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<PurchaseOrder>().WithMany().HasForeignKey(x => x.PurchaseOrderId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Number).HasMaxLength(60);
            e.Property(x => x.Notes).HasMaxLength(1000);
            e.Property(x => x.RejectionReason).HasMaxLength(500);
            e.Property(x => x.IdempotencyKey).HasMaxLength(100);
            e.Property(x => x.Version).IsRowVersion();
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.SupplierReference).HasMaxLength(100);
            e.Property(x => x.Terms).HasMaxLength(2000);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.QuotationId).OnDelete(DeleteBehavior.Cascade);
            e.ToTable(t => t.HasCheckConstraint("ck_supplier_quotations", "valid_until >= quotation_date AND total_amount = taxable_amount + tax_amount"));
        });
        m.Entity<SupplierQuotationLine>(e =>
        {
            e.HasIndex(x => new { x.QuotationId, x.LineNo }).IsUnique();
            e.HasIndex(x => x.RequisitionLineId);
            e.HasOne<PurchaseRequisitionLine>().WithMany().HasForeignKey(x => x.RequisitionLineId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Description).HasMaxLength(500);
            e.Property(x => x.Uom).HasMaxLength(20);
            e.Property(x => x.Quantity).HasPrecision(18, 3);
            e.Property(x => x.Rate).HasPrecision(18, 4);
            e.Property(x => x.GstRate).HasPrecision(5, 2);
            e.ToTable(t => t.HasCheckConstraint("ck_supplier_quotation_lines", "quantity > 0 AND rate >= 0 AND gst_rate BETWEEN 0 AND 100 AND delivery_days BETWEEN 0 AND 3650"));
        });

        m.Entity<ContraVoucher>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.IdempotencyKey }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.Status, x.VoucherDate });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.FromAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.ToAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Journal>().WithMany().HasForeignKey(x => x.JournalId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Number).HasMaxLength(60);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Reference).HasMaxLength(100);
            e.Property(x => x.Notes).HasMaxLength(1000);
            e.Property(x => x.RejectionReason).HasMaxLength(500);
            e.Property(x => x.IdempotencyKey).HasMaxLength(100);
            e.Property(x => x.Version).IsRowVersion();
            e.ToTable(t => t.HasCheckConstraint("ck_contra_vouchers", "amount > 0 AND from_account_id <> to_account_id"));
        });

        m.Entity<CustomerRefund>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.IdempotencyKey }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.CustomerId, x.Status });
            e.HasIndex(x => x.CustomerReceiptId);
            e.HasIndex(x => x.CustomerNoteId);
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<CustomerReceipt>().WithMany().HasForeignKey(x => x.CustomerReceiptId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<CustomerNote>().WithMany().HasForeignKey(x => x.CustomerNoteId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.PaidFromAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Journal>().WithMany().HasForeignKey(x => x.JournalId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Number).HasMaxLength(60);
            e.Property(x => x.Notes).HasMaxLength(1000);
            e.Property(x => x.RejectionReason).HasMaxLength(500);
            e.Property(x => x.IdempotencyKey).HasMaxLength(100);
            e.Property(x => x.Version).IsRowVersion();
            e.Property(x => x.Source).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Mode).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Reference).HasMaxLength(100);
            e.ToTable(t => t.HasCheckConstraint("ck_customer_refunds", "amount > 0 AND ((source = 'Receipt' AND customer_receipt_id IS NOT NULL AND customer_note_id IS NULL) OR (source = 'CreditNote' AND customer_note_id IS NOT NULL AND customer_receipt_id IS NULL))"));
        });
    }
}
