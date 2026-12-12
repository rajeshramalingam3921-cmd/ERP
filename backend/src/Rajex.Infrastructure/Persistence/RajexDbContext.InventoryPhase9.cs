using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Inventory;
using Rajex.Domain.Organization;
using Rajex.Domain.Purchasing;
using Rajex.Domain.Sales;

namespace Rajex.Infrastructure.Persistence;

/// <summary>Phase 9 inventory: alternate units, serial numbers, two-step transfers, hard reservations and landed costs.</summary>
public partial class RajexDbContext
{
    public DbSet<ItemUnit> ItemUnits => Set<ItemUnit>();
    public DbSet<SerialNumber> SerialNumbers => Set<SerialNumber>();
    public DbSet<StockMovementSerial> StockMovementSerials => Set<StockMovementSerial>();
    public DbSet<StockTransferReceipt> StockTransferReceipts => Set<StockTransferReceipt>();
    public DbSet<StockTransferReceiptLine> StockTransferReceiptLines => Set<StockTransferReceiptLine>();
    public DbSet<LandedCostVoucher> LandedCostVouchers => Set<LandedCostVoucher>();
    public DbSet<LandedCostCharge> LandedCostCharges => Set<LandedCostCharge>();
    public DbSet<LandedCostReceipt> LandedCostReceipts => Set<LandedCostReceipt>();
    public DbSet<LandedCostAllocation> LandedCostAllocations => Set<LandedCostAllocation>();

    private const string EmptyTextArray = "'{}'::text[]";

    private static void ConfigureInventoryPhase9(ModelBuilder m)
    {
        // Unit factors on document lines: existing rows are in the stock unit (factor 1).
        m.Entity<PurchaseOrderLine>(e =>
        {
            e.Property(x => x.UnitFactor).HasPrecision(18, 6).HasDefaultValue(1m);
            e.ToTable(t => t.HasCheckConstraint("ck_po_lines_unit_factor", "unit_factor > 0"));
        });
        m.Entity<SalesQuotationLine>(e =>
        {
            e.Property(x => x.UnitFactor).HasPrecision(18, 6).HasDefaultValue(1m);
            e.ToTable(t => t.HasCheckConstraint("ck_sales_quotation_lines_unit_factor", "unit_factor > 0"));
        });
        m.Entity<SalesOrderLine>(e =>
        {
            e.Property(x => x.UnitFactor).HasPrecision(18, 6).HasDefaultValue(1m);
            e.Property(x => x.ReservedQuantity).HasPrecision(18, 3);
            e.ToTable(t => t.HasCheckConstraint("ck_sales_order_lines_unit_factor", "unit_factor > 0 AND reserved_quantity >= 0"));
        });
        m.Entity<SalesInvoiceLine>(e =>
        {
            e.Property(x => x.UnitFactor).HasPrecision(18, 6).HasDefaultValue(1m);
            e.ToTable(t => t.HasCheckConstraint("ck_sales_invoice_lines_unit_factor", "unit_factor > 0"));
        });
        // Landed-cost revaluations move value without quantity (source LandedCost); every other movement has a quantity.
        m.Entity<StockMovement>(e => e.ToTable(t => t.HasCheckConstraint("ck_stock_movements",
            "(quantity <> 0 OR source_type = 'LandedCost') AND unit_cost >= 0 AND sign(value) * sign(quantity) >= 0 AND balance_quantity >= 0 AND balance_value >= 0")));

        // Serial lists on stock document lines (empty for items without serial tracking and for existing rows).
        m.Entity<GoodsReceiptLine>(e => e.Property(x => x.SerialNos).HasDefaultValueSql(EmptyTextArray));
        m.Entity<DeliveryLine>(e => e.Property(x => x.SerialNos).HasDefaultValueSql(EmptyTextArray));
        m.Entity<CustomerNoteLine>(e => e.Property(x => x.SerialNos).HasDefaultValueSql(EmptyTextArray));
        m.Entity<StockAdjustmentLine>(e => e.Property(x => x.SerialNos).HasDefaultValueSql(EmptyTextArray));
        m.Entity<StockTransferLine>(e => e.Property(x => x.SerialNos).HasDefaultValueSql(EmptyTextArray));
        m.Entity<StockTransferReceiptLine>(e => e.Property(x => x.SerialNos).HasDefaultValueSql(EmptyTextArray));

        m.Entity<ItemUnit>(e =>
        {
            e.HasIndex(x => new { x.ItemId, x.UnitId }).IsUnique();
            e.HasIndex(x => x.CompanyId);
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Unit>().WithMany().HasForeignKey(x => x.UnitId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Factor).HasPrecision(18, 6);
            e.ToTable(t => t.HasCheckConstraint("ck_item_units", "factor > 0"));
        });

        m.Entity<SerialNumber>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.ItemId, x.SerialNo }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.SerialNo });
            e.HasIndex(x => new { x.ItemId, x.WarehouseId, x.Status });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<StockMovement>().WithMany().HasForeignKey(x => x.LastMovementId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.SerialNo).HasMaxLength(60);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        });
        m.Entity<StockMovementSerial>(e =>
        {
            e.HasIndex(x => new { x.MovementId, x.SerialId }).IsUnique();
            e.HasIndex(x => x.SerialId);
            e.HasOne<StockMovement>().WithMany().HasForeignKey(x => x.MovementId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<SerialNumber>().WithMany().HasForeignKey(x => x.SerialId).OnDelete(DeleteBehavior.Restrict);
        });

        m.Entity<StockTransfer>(e =>
        {
            e.Property(x => x.Mode).HasConversion<string>().HasMaxLength(20).HasDefaultValue(StockTransferMode.OneStep);
            e.Property(x => x.ShortageReason).HasMaxLength(500);
            e.HasOne<Journal>().WithMany().HasForeignKey(x => x.DispatchJournalId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Journal>().WithMany().HasForeignKey(x => x.ShortageJournalId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.ShortageAccountId).OnDelete(DeleteBehavior.Restrict);
        });
        m.Entity<StockTransferLine>(e =>
        {
            e.Property(x => x.ReceivedQuantity).HasPrecision(18, 3);
            e.Property(x => x.ShortageQuantity).HasPrecision(18, 3);
            e.ToTable(t => t.HasCheckConstraint("ck_stock_transfer_lines_transit",
                "received_quantity >= 0 AND shortage_quantity >= 0 AND received_quantity + shortage_quantity <= quantity AND received_value >= 0 AND shortage_value >= 0"));
        });
        m.Entity<StockTransferReceipt>(e =>
        {
            e.HasIndex(x => x.TransferId);
            e.HasIndex(x => new { x.CompanyId, x.IdempotencyKey }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<StockTransfer>().WithMany().HasForeignKey(x => x.TransferId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Journal>().WithMany().HasForeignKey(x => x.JournalId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Notes).HasMaxLength(1000);
            e.Property(x => x.IdempotencyKey).HasMaxLength(100);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.ReceiptId).OnDelete(DeleteBehavior.Restrict);
        });
        m.Entity<StockTransferReceiptLine>(e =>
        {
            e.HasIndex(x => x.TransferLineId);
            e.HasOne<StockTransferLine>().WithMany().HasForeignKey(x => x.TransferLineId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Quantity).HasPrecision(18, 3);
            e.ToTable(t => t.HasCheckConstraint("ck_stock_transfer_receipt_lines", "quantity > 0 AND value >= 0"));
        });

        m.Entity<LandedCostVoucher>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.IdempotencyKey }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.Status });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.ChargeAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<SupplierInvoice>().WithMany().HasForeignKey(x => x.SupplierInvoiceId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Journal>().WithMany().HasForeignKey(x => x.JournalId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Basis).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Number).HasMaxLength(60);
            e.Property(x => x.Notes).HasMaxLength(1000);
            e.Property(x => x.CancelReason).HasMaxLength(500);
            e.Property(x => x.IdempotencyKey).HasMaxLength(100);
            e.Property(x => x.Version).IsRowVersion();
            e.HasMany(x => x.Charges).WithOne().HasForeignKey(l => l.VoucherId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Receipts).WithOne().HasForeignKey(l => l.VoucherId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Allocations).WithOne().HasForeignKey(l => l.VoucherId).OnDelete(DeleteBehavior.Cascade);
            e.ToTable(t => t.HasCheckConstraint("ck_landed_cost_vouchers",
                "total_amount >= 0 AND capitalised_amount >= 0 AND expensed_amount >= 0"));
        });
        m.Entity<LandedCostCharge>(e =>
        {
            e.HasIndex(x => new { x.VoucherId, x.LineNo }).IsUnique();
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Description).HasMaxLength(200);
            e.ToTable(t => t.HasCheckConstraint("ck_landed_cost_charges", "amount > 0"));
        });
        m.Entity<LandedCostReceipt>(e =>
        {
            e.HasIndex(x => new { x.VoucherId, x.GoodsReceiptId }).IsUnique();
            e.HasIndex(x => x.GoodsReceiptId);
            e.HasOne<GoodsReceipt>().WithMany().HasForeignKey(x => x.GoodsReceiptId).OnDelete(DeleteBehavior.Restrict);
        });
        m.Entity<LandedCostAllocation>(e =>
        {
            e.HasIndex(x => x.VoucherId);
            e.HasIndex(x => x.GoodsReceiptLineId);
            e.HasOne<GoodsReceiptLine>().WithMany().HasForeignKey(x => x.GoodsReceiptLineId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<StockMovement>().WithMany().HasForeignKey(x => x.MovementId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.ReceivedQuantity).HasPrecision(18, 3);
            e.Property(x => x.OnHandQuantity).HasPrecision(18, 3);
            e.Property(x => x.BasisAmount).HasPrecision(18, 3);
            e.ToTable(t => t.HasCheckConstraint("ck_landed_cost_allocations",
                "amount >= 0 AND capitalised_amount >= 0 AND expensed_amount >= 0 AND capitalised_amount + expensed_amount = amount AND on_hand_quantity >= 0 AND on_hand_quantity <= received_quantity"));
        });
    }
}
