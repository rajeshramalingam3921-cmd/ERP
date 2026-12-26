namespace Rajex.Infrastructure.Services.Tally;

/// <summary>What the import takes from a Tally backup. Amounts follow Tally: credit is positive, debit negative.</summary>
public sealed record TallyBackup(string CompanyName, string CompanyId, DateOnly BooksFrom, IReadOnlyList<TallyGroup> Groups, IReadOnlyList<TallyLedger> Ledgers,
    IReadOnlyList<TallyItem> Items, IReadOnlyList<TallyVoucher> Vouchers, int CancelledVouchers, int VouchersOutsideBooks);

/// <summary>An account group; <paramref name="Path"/> lists it and the groups above it, the primary group last.</summary>
public sealed record TallyGroup(int Id, string Name, int? ParentId, IReadOnlyList<int> Path);

public sealed record TallyLedger(int Id, string Name, IReadOnlyList<int> Groups, decimal Opening, string? Gstin, string? Pan, string? State, string? Address,
    int? CreditDays, decimal? OpeningBills);

public sealed record TallyItem(int Id, string Name, string? StockGroup, string? Unit, string? Hsn, decimal? GstRate, decimal OpeningValue);

public sealed record TallyVoucher(int Id, string Type, string? Number, DateOnly Date, string? Narration, IReadOnlyList<TallyEntry> Entries);
public readonly record struct TallyEntry(int LedgerId, decimal Amount);
