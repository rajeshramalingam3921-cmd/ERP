using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using MigraDoc.DocumentObjectModel;
using PdfUnit = MigraDoc.DocumentObjectModel.Unit;
using Rajex.Domain.Accounting;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Inventory;
using Rajex.Domain.Purchasing;
using Rajex.Domain.Sales;
using Rajex.Domain.Tax;
using Rajex.Infrastructure.Documents;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Inventory;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Services.Sales;

public record PosLineInput(Guid ItemId, [Range(0.001, 999999)] decimal Quantity, decimal? Rate = null,
    [Range(0, 100)] decimal DiscountPercent = 0m, bool PriceIncludesTax = false, string? BatchNo = null, List<string>? SerialNos = null);

public record PosCheckoutInput(Guid BranchId, Guid WarehouseId, DateOnly SaleDate,
    Guid DepositAccountId, PaymentMode PaymentMode,
    [Required, MinLength(1), MaxLength(200)] List<PosLineInput> Lines,
    Guid? CustomerId = null, [MaxLength(100)] string? PaymentReference = null,
    decimal? AmountTendered = null, [MaxLength(500)] string? Notes = null);

public record PosCheckoutResult(Guid InvoiceId, string InvoiceNumber, Guid ReceiptId, string ReceiptNumber,
    Guid CustomerId, string CustomerName, decimal TaxableAmount, decimal Cgst, decimal Sgst, decimal Igst,
    decimal TotalAmount, decimal AmountTendered, decimal ChangeDue, decimal CogsAmount, Guid? CogsJournalId);

public record PosItemLookup(Guid Id, string Code, string? Barcode, string Name, string Uom, ItemType Type,
    string? HsnCode, decimal GstRate, decimal Rate, decimal OnHand);

/// <summary>
/// Tally-style Retail POS quick billing: atomically issues stock (FIFO/WeightedAvg/FEFO via StockEngine + COGS journal),
/// posts a GST Sales Invoice (included in GSTR-1/3B/HSN/Sales Register), and settles a Customer Receipt in one transaction.
/// </summary>
public class PosService(
    RajexDbContext db,
    SalesSupport salesSupport,
    PurchasingSupport purchSupport,
    StockEngine stock,
    JournalService journals,
    PriceListService priceLists,
    AuditWriter audit)
{
    public const string CogsSource = "PosCogs";

    public async Task<List<PosItemLookup>> LookupItemsAsync(Actor actor, Guid warehouseId, string? search, Guid? customerId, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesInvoice);
        var q = db.Items.AsNoTracking().Where(i => i.CompanyId == actor.CompanyId && i.IsActive);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = $"%{search.Trim()}%";
            q = q.Where(i => EF.Functions.ILike(i.Code, term) || (i.Barcode != null && EF.Functions.ILike(i.Barcode, term)) || EF.Functions.ILike(i.Name, term));
        }
        var items = await q.OrderBy(i => i.Name).Take(50).ToListAsync(ct);
        var itemIds = items.Select(i => i.Id).ToList();
        var unitIds = items.Select(i => i.UnitId).Distinct().ToList();
        var units = await db.Units.AsNoTracking().Where(u => unitIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Code, ct);
        var stockMap = await db.StockBalances.AsNoTracking().Where(b => b.CompanyId == actor.CompanyId && b.WarehouseId == warehouseId && itemIds.Contains(b.ItemId))
            .ToDictionaryAsync(b => b.ItemId, b => b.Quantity - b.QualityQuantity - b.BlockedQuantity, ct);

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var result = new List<PosItemLookup>(items.Count);
        foreach (var i in items)
        {
            var resolved = await priceLists.ResolveAsync(actor, i.Id, customerId, null, 1m, today, PriceListKind.Sales, ct);
            result.Add(new(i.Id, i.Code, i.Barcode, i.Name, units.GetValueOrDefault(i.UnitId, "NOS"), i.Type,
                i.HsnCode, i.GstRate, resolved.Rate, stockMap.GetValueOrDefault(i.Id)));
        }
        return result;
    }

    public async Task<PosCheckoutResult> CheckoutAsync(Actor actor, PosCheckoutInput input, string? idempotencyKey, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesInvoice);
        actor.Require(Permissions.ReceiptsCreate);
        if (input.Lines is not { Count: > 0 }) throw new BusinessRuleException("pos.lines", "Add at least one item to checkout.");

        var branch = await salesSupport.BranchAsync(actor, input.BranchId, ct);
        var wh = await db.Warehouses.AsNoTracking().FirstOrDefaultAsync(w => w.Id == input.WarehouseId && w.CompanyId == actor.CompanyId && w.IsActive, ct)
            ?? throw new BusinessRuleException("pos.warehouse", "Active warehouse not found.");
        actor.RequireBranch(wh.BranchId);

        var depositAccount = await db.Accounts.AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == input.DepositAccountId && a.CompanyId == actor.CompanyId && !a.IsGroup && a.IsActive
                && (a.Subtype == AccountSubtype.Cash || a.Subtype == AccountSubtype.Bank), ct)
            ?? throw new BusinessRuleException("pos.deposit_account", "Choose an active Cash or Bank ledger for POS payment.");

        var itemIds = input.Lines.Select(l => l.ItemId).Distinct().ToList();
        var items = await db.Items.AsNoTracking().Where(i => i.CompanyId == actor.CompanyId && itemIds.Contains(i.Id) && i.IsActive)
            .ToDictionaryAsync(i => i.Id, ct);
        if (items.Count != itemIds.Count) throw new BusinessRuleException("pos.item", "One or more items were not found or inactive.");
        var unitIds = items.Values.Select(i => i.UnitId).Distinct().ToList();
        var units = await db.Units.AsNoTracking().Where(u => unitIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, ct);

        var defaultIncome = await db.Accounts.AsNoTracking()
            .Where(a => a.CompanyId == actor.CompanyId && !a.IsGroup && a.IsActive && a.Type == AccountType.Income)
            .OrderBy(a => a.Code).Select(a => a.Id).FirstOrDefaultAsync(ct);
        if (defaultIncome == Guid.Empty) throw new BusinessRuleException("pos.income_account", "No active income account found.");

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        // Resolve customer or auto-create Walk-in Customer (B2C).
        Customer customer;
        if (input.CustomerId is { } cid)
        {
            customer = await salesSupport.CustomerAsync(actor.CompanyId, cid, requireActive: true, ct);
        }
        else
        {
            customer = await db.Customers.FirstOrDefaultAsync(c => c.CompanyId == actor.CompanyId && c.Code == "WALKIN", ct)
                ?? await CreateWalkInCustomerAsync(actor.CompanyId, branch.StateCode, ct);
        }

        var (placeOfSupply, isInterState) = await salesSupport.SupplyAsync(actor.CompanyId, branch, customer, customer.StateCode, ct);

        // 1. Insert SalesInvoice in Draft first (honoring sales_invoices PostgreSQL triggers).
        var inv = new SalesInvoice
        {
            CompanyId = actor.CompanyId, BranchId = branch.Id, CustomerId = customer.Id,
            InvoiceDate = input.SaleDate, DueDate = input.SaleDate, PlaceOfSupply = placeOfSupply,
            IsInterState = isInterState, Status = SalesInvoiceStatus.Draft,
            BuyerGstin = customer.Gstin, BuyerGstTreatment = customer.GstTreatment,
            Notes = string.IsNullOrWhiteSpace(input.Notes) ? "POS Retail Sale" : input.Notes.Trim(),
            IdempotencyKey = idempotencyKey
        };

        var lineNo = 0;
        var stockInputs = new List<(PosLineInput Input, Item Item, Guid InvoiceLineId)>();
        foreach (var l in input.Lines)
        {
            lineNo++;
            var item = items[l.ItemId];
            var unit = units[item.UnitId];
            if (!unit.AllowsFraction && l.Quantity != Math.Truncate(l.Quantity))
                throw new BusinessRuleException("pos.qty", $"Line {lineNo}: {item.Code} uses {unit.Code} and requires a whole number quantity.");
            var rate = l.Rate ?? (await priceLists.ResolveAsync(actor, item.Id, customer.Id, null, l.Quantity, input.SaleDate, PriceListKind.Sales, ct)).Rate;
            var il = new SalesInvoiceLine
            {
                SalesInvoiceId = inv.Id, ItemId = item.Id, AccountId = item.IncomeAccountId ?? defaultIncome,
                Description = item.Name, HsnCode = item.HsnCode, Uom = unit.Code, UnitFactor = 1m
            };
            SalesSupport.Price(il, lineNo, l.Quantity, rate, l.DiscountPercent, item.GstRate, isInterState, l.PriceIncludesTax);
            inv.Lines.Add(il);
            if (item.Type == ItemType.Stock) stockInputs.Add((l, item, il.Id));
        }
        await salesSupport.CheckTaxAsync(actor.CompanyId, customer, input.SaleDate, inv.Lines, taxInvoice: true, ct);
        SalesSupport.Totals(inv, inv.Lines);
        if (inv.TotalAmount <= 0) throw new BusinessRuleException("pos.zero", "POS total must be positive.");

        var tendered = input.AmountTendered ?? inv.TotalAmount;
        if (tendered < inv.TotalAmount) throw new BusinessRuleException("pos.tendered", $"Amount tendered ({tendered:0.00}) is less than bill total ({inv.TotalAmount:0.00}).");

        db.SalesInvoices.Add(inv);
        await db.SaveChangesAsync(ct);

        // 2. Post Sales Invoice journal & assign invoice number.
        inv.Number = await salesSupport.NumberAsync(actor.CompanyId, inv.BranchId, inv.InvoiceDate, SalesInvoiceService.DocType, SalesInvoiceService.Prefix, ct);
        var invJLines = new List<JournalLineInput> { new(customer.ReceivableAccountId, inv.TotalAmount, 0, $"POS Invoice {inv.Number}", null, PartyType.Customer, customer.Id) };
        foreach (var g in inv.Lines.Where(x => x.TaxableAmount > 0).GroupBy(x => x.AccountId))
            invJLines.Add(new(g.Key, 0, g.Sum(x => x.TaxableAmount), "POS Sales"));
        if (inv.Cgst > 0) invJLines.Add(new(await salesSupport.SystemAccountAsync(actor.CompanyId, AccountSubtype.OutputCgst, ct), 0, inv.Cgst, "Output CGST"));
        if (inv.Sgst > 0) invJLines.Add(new(await salesSupport.SystemAccountAsync(actor.CompanyId, AccountSubtype.OutputSgst, ct), 0, inv.Sgst, "Output SGST"));
        if (inv.Igst > 0) invJLines.Add(new(await salesSupport.SystemAccountAsync(actor.CompanyId, AccountSubtype.OutputIgst, ct), 0, inv.Igst, "Output IGST"));
        var invJournal = await journals.PostSystemJournalAsync(actor, inv.BranchId, inv.InvoiceDate, $"POS sale {inv.Number} to {customer.Name}", inv.Number, SalesInvoiceService.Source, inv.Id, invJLines, ct);
        inv.JournalId = invJournal.Id;
        inv.Status = SalesInvoiceStatus.Posted;
        await db.SaveChangesAsync(ct);

        // 3. Issue stock items & post COGS journal atomically.
        decimal totalCogs = 0m;
        Guid? cogsJournalId = null;
        if (stockInputs.Count > 0)
        {
            await stock.LockAsync(actor.CompanyId, actor.UserId, stockInputs.Select(s => (s.Item.Id, wh.Id)), ct);
            var src = new StockSource(CogsSource, inv.Id, inv.Number, inv.BranchId, inv.InvoiceDate);
            var cogsMap = new Dictionary<Guid, decimal>();
            var invMap = new Dictionary<Guid, decimal>();
            foreach (var (lineIn, item, lineId) in stockInputs)
            {
                var moves = await stock.IssueAsync(src, new StockOut(item.Id, wh.Id, lineIn.Quantity, lineIn.BatchNo, lineId, AllowExpired: false, Serials: lineIn.SerialNos), ct);
                var cost = -moves.Sum(m => m.Value);
                totalCogs += cost;
                if (cost > 0)
                {
                    cogsMap[item.CogsAccountId!.Value] = cogsMap.GetValueOrDefault(item.CogsAccountId!.Value) + cost;
                    invMap[item.InventoryAccountId!.Value] = invMap.GetValueOrDefault(item.InventoryAccountId!.Value) + cost;
                }
            }
            if (totalCogs > 0)
            {
                var cogsLines = cogsMap.Select(kv => new JournalLineInput(kv.Key, kv.Value, 0, $"POS COGS {inv.Number}"))
                    .Concat(invMap.Select(kv => new JournalLineInput(kv.Key, 0, kv.Value, $"POS stock issued {inv.Number}"))).ToList();
                var cj = await journals.PostSystemJournalAsync(actor, inv.BranchId, inv.InvoiceDate, $"POS cost of goods sold {inv.Number}", inv.Number, CogsSource, inv.Id, cogsLines, ct);
                cogsJournalId = cj.Id;
            }
            await db.SaveChangesAsync(ct);
        }

        // 4. Insert & Post Customer Receipt settling 100% of the POS bill immediately.
        var receipt = new CustomerReceipt
        {
            CompanyId = actor.CompanyId, BranchId = inv.BranchId, CustomerId = customer.Id,
            ReceiptDate = input.SaleDate, DepositAccountId = depositAccount.Id, Amount = inv.TotalAmount,
            Mode = input.PaymentMode, Reference = PurchasingSupport.Clean(input.PaymentReference, 100),
            Status = CustomerReceiptStatus.Draft, Notes = $"POS settlement for {inv.Number}"
        };
        receipt.Allocations.Add(new ReceiptAllocation { ReceiptId = receipt.Id, SalesInvoiceId = inv.Id, Amount = inv.TotalAmount });
        db.CustomerReceipts.Add(receipt);
        await db.SaveChangesAsync(ct);

        receipt.Number = await salesSupport.NumberAsync(actor.CompanyId, receipt.BranchId, receipt.ReceiptDate, CustomerReceiptService.DocType, CustomerReceiptService.Prefix, ct);
        var recJLines = new List<JournalLineInput>
        {
            new(depositAccount.Id, receipt.Amount, 0, $"POS receipt {receipt.Number} ({receipt.Mode})"),
            new(customer.ReceivableAccountId, 0, receipt.Amount, $"POS settlement {inv.Number}", null, PartyType.Customer, customer.Id),
        };
        var recJournal = await journals.PostSystemJournalAsync(actor, receipt.BranchId, receipt.ReceiptDate, $"POS receipt {receipt.Number} from {customer.Name}", receipt.Number, CustomerReceiptService.Source, receipt.Id, recJLines, ct);
        receipt.JournalId = recJournal.Id;
        receipt.Status = CustomerReceiptStatus.Posted;

        audit.Add(actor.CompanyId, "pos.checkout", nameof(SalesInvoice), inv.Id, new { inv.Number, receipt = receipt.Number, inv.TotalAmount, totalCogs, input.PaymentMode });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return new(inv.Id, inv.Number, receipt.Id, receipt.Number, customer.Id, customer.Name,
            inv.TaxableAmount, inv.Cgst, inv.Sgst, inv.Igst, inv.TotalAmount, tendered, tendered - inv.TotalAmount, totalCogs, cogsJournalId);
    }

    /// <summary>Generates a compact 80mm thermal-style POS receipt PDF.</summary>
    public async Task<(byte[] Pdf, string FileName)> ReceiptPdfAsync(Actor actor, Guid invoiceId, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesView);
        var inv = await db.SalesInvoices.AsNoTracking().Include(i => i.Lines)
            .FirstOrDefaultAsync(i => i.Id == invoiceId && i.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("POS invoice not found.");
        actor.RequireBranch(inv.BranchId);
        var company = await db.Companies.AsNoTracking().FirstAsync(c => c.Id == actor.CompanyId, ct);
        var branch = await db.Branches.AsNoTracking().FirstAsync(b => b.Id == inv.BranchId, ct);
        var customer = await db.Customers.AsNoTracking().FirstAsync(c => c.Id == inv.CustomerId, ct);

        PdfSupport.EnsureFonts();
        var doc = new Document();
        doc.Info.Title = $"POS Receipt {inv.Number}";
        doc.Styles[StyleNames.Normal]!.Font.Name = BundledFontResolver.Family;
        doc.Styles[StyleNames.Normal]!.Font.Size = 7.5;
        var sec = doc.AddSection();
        sec.PageSetup.PageWidth = PdfUnit.FromMillimeter(80);
        sec.PageSetup.PageHeight = PdfUnit.FromMillimeter(200);
        sec.PageSetup.LeftMargin = sec.PageSetup.RightMargin = PdfUnit.FromMillimeter(4);
        sec.PageSetup.TopMargin = sec.PageSetup.BottomMargin = PdfUnit.FromMillimeter(5);

        void Center(string txt, double size = 7.5, bool bold = false)
        {
            var p = sec.AddParagraph(txt);
            p.Format.Alignment = ParagraphAlignment.Center;
            p.Format.Font.Size = size; p.Format.Font.Bold = bold;
        }
        Center(company.LegalName ?? company.Name, 9.5, true);
        if (!string.IsNullOrWhiteSpace(branch.Address ?? company.Address)) Center((branch.Address ?? company.Address)!.Replace('\n', ' '), 6.5);
        if (!string.IsNullOrWhiteSpace(branch.Gstin ?? company.Gstin)) Center($"GSTIN: {branch.Gstin ?? company.Gstin}", 7);
        Center("--------------------------------", 7);
        Center("TAX INVOICE / POS RECEIPT", 8, true);
        sec.AddParagraph($"Bill: {inv.Number}   Date: {PdfSupport.Date(inv.InvoiceDate)}");
        sec.AddParagraph($"Customer: {customer.Name}");
        Center("--------------------------------", 7);

        var t = sec.AddTable();
        t.AddColumn(PdfUnit.FromMillimeter(34)); t.AddColumn(PdfUnit.FromMillimeter(12)); t.AddColumn(PdfUnit.FromMillimeter(12)); t.AddColumn(PdfUnit.FromMillimeter(14));
        var hdr = t.AddRow(); hdr.Format.Font.Bold = true;
        hdr.Cells[0].AddParagraph("Item"); hdr.Cells[1].AddParagraph("Qty").Format.Alignment = ParagraphAlignment.Right;
        hdr.Cells[2].AddParagraph("Rate").Format.Alignment = ParagraphAlignment.Right; hdr.Cells[3].AddParagraph("Amt").Format.Alignment = ParagraphAlignment.Right;
        foreach (var l in inv.Lines.OrderBy(x => x.LineNo))
        {
            var r = t.AddRow();
            r.Cells[0].AddParagraph(l.Description);
            r.Cells[1].AddParagraph($"{l.Quantity:0.###}").Format.Alignment = ParagraphAlignment.Right;
            r.Cells[2].AddParagraph(PdfSupport.Money(l.Rate)).Format.Alignment = ParagraphAlignment.Right;
            r.Cells[3].AddParagraph(PdfSupport.Money(l.TaxableAmount + l.Cgst + l.Sgst + l.Igst)).Format.Alignment = ParagraphAlignment.Right;
        }
        Center("--------------------------------", 7);
        sec.AddParagraph($"Taxable: ₹ {PdfSupport.Money(inv.TaxableAmount)}").Format.Alignment = ParagraphAlignment.Right;
        if (inv.Cgst > 0) sec.AddParagraph($"CGST: ₹ {PdfSupport.Money(inv.Cgst)}").Format.Alignment = ParagraphAlignment.Right;
        if (inv.Sgst > 0) sec.AddParagraph($"SGST: ₹ {PdfSupport.Money(inv.Sgst)}").Format.Alignment = ParagraphAlignment.Right;
        if (inv.Igst > 0) sec.AddParagraph($"IGST: ₹ {PdfSupport.Money(inv.Igst)}").Format.Alignment = ParagraphAlignment.Right;
        var tot = sec.AddParagraph($"GRAND TOTAL: ₹ {PdfSupport.Money(inv.TotalAmount)}");
        tot.Format.Alignment = ParagraphAlignment.Right; tot.Format.Font.Bold = true; tot.Format.Font.Size = 9;
        Center("Thank you for your business!", 7.5, true);

        var safe = new string((inv.Number ?? "pos").Select(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' ? ch : '-').ToArray());
        return (PdfSupport.Render(doc), $"pos-receipt_{safe}.pdf");
    }

    private async Task<Customer> CreateWalkInCustomerAsync(Guid companyId, string? stateCode, CancellationToken ct)
    {
        var recAcc = await purchSupport.SystemAccountAsync(companyId, AccountSubtype.Receivable, ct);
        var c = new Customer
        {
            CompanyId = companyId, Code = "WALKIN", Name = "Walk-in Customer", LegalName = "Walk-in Retail Customer",
            StateCode = stateCode, PaymentTermsDays = 0, ReceivableAccountId = recAcc,
            GstTreatment = CustomerGstTreatment.Unregistered, IsActive = true
        };
        db.Customers.Add(c);
        await db.SaveChangesAsync(ct);
        return c;
    }
}
