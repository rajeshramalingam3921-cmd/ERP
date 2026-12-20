using Rajex.Domain.Common;

namespace Rajex.Domain.Sales;

public enum DunningNoticeStatus { Issued, Cancelled }
public enum CollectionNoteKind { Call, Email, Visit, Promise, Dispute, Other }

/// <summary>
/// A payment reminder sent to a customer for overdue invoices. Levels escalate (1 friendly reminder, 2 firm reminder, 3 final notice) when a
/// customer stays overdue after the previous notice. The lines are a snapshot of what was overdue on the notice date. Never deleted; a notice
/// sent in error is cancelled with a reason.
/// </summary>
public class DunningNotice : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public Guid CustomerId { get; set; }
    public string Number { get; set; } = "";
    public DateOnly NoticeDate { get; set; }
    public int Level { get; set; }
    public decimal TotalOverdue { get; set; }
    public DunningNoticeStatus Status { get; set; }
    public DateTimeOffset? CancelledAt { get; set; }
    public Guid? CancelledBy { get; set; }
    public string? CancelReason { get; set; }
    public string? IdempotencyKey { get; set; }
    public List<DunningNoticeLine> Lines { get; set; } = [];
}

public class DunningNoticeLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid NoticeId { get; set; }
    public Guid SalesInvoiceId { get; set; }
    public string InvoiceNumber { get; set; } = "";
    public DateOnly InvoiceDate { get; set; }
    public DateOnly DueDate { get; set; }
    public int DaysOverdue { get; set; }
    public decimal Outstanding { get; set; }
}

/// <summary>Collection follow-up log for a customer: calls, visits, promises to pay, disputes. Append-only.</summary>
public class CollectionNote : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid CustomerId { get; set; }
    public Guid? SalesInvoiceId { get; set; }
    public DateOnly NoteDate { get; set; }
    public CollectionNoteKind Kind { get; set; }
    public string Note { get; set; } = "";
    public DateOnly? PromiseDate { get; set; }
    public decimal? PromiseAmount { get; set; }
}
