using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Crm;
using Rajex.Domain.Identity;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Services.Phase3;

public record ContactInput(Guid CustomerId, [Required, MaxLength(150)] string Name, [MaxLength(100)] string? Designation, [MaxLength(200), EmailAddress] string? Email,
    [MaxLength(30)] string? Phone, bool IsPrimary, bool IsActive, [MaxLength(1000)] string? Notes);
public record ContactView(Guid Id, Guid CustomerId, string CustomerCode, string CustomerName, string Name, string? Designation, string? Email, string? Phone,
    bool IsPrimary, bool IsActive, string? Notes, DateTimeOffset CreatedAt);
public record ActivityInput(Guid CustomerId, Guid? ContactId, CustomerActivityKind Kind, DateTimeOffset ActivityAt, [Required, MaxLength(200)] string Subject,
    [MaxLength(2000)] string? Notes, DateOnly? FollowUpOn);
public record FollowUpDoneInput([Required, MaxLength(1000)] string Outcome);
public record ActivityView(Guid Id, Guid CustomerId, string CustomerCode, string CustomerName, Guid? ContactId, string? ContactName, CustomerActivityKind Kind,
    DateTimeOffset ActivityAt, string Subject, string? Notes, DateOnly? FollowUpOn, bool FollowUpDone, DateTimeOffset? FollowUpDoneAt, string? FollowUpOutcome,
    bool Overdue, Guid? CreatedBy, DateTimeOffset CreatedAt);
/// <summary>An account (customer) seen from CRM: its contacts, the last activity and what is still to follow up.</summary>
public record AccountRow(Guid CustomerId, string Code, string Name, int Contacts, string? PrimaryContact, DateTimeOffset? LastActivityAt, int OpenFollowUps,
    int OverdueFollowUps, DateOnly? NextFollowUp);

/// <summary>
/// CRM contacts and customer activities (13). A customer is the CRM account; contacts are the people at it, and every call, meeting or visit
/// is logged as an activity with an optional follow-up date. A follow-up is closed with its outcome; activities are never deleted.
/// Reading needs <c>sales.view</c> or <c>customers.view</c>; recording needs <c>customers.manage</c> or <c>sales.create</c>.
/// </summary>
public class CustomerEngagementService(RajexDbContext db, AuditWriter audit)
{
    private static void RequireRead(Actor a)
    {
        if (!a.Has(Permissions.SalesView) && !a.Has(Permissions.CustomersView)) a.Require(Permissions.CustomersView);
    }

    private static void RequireWrite(Actor a)
    {
        if (!a.Has(Permissions.CustomersManage) && !a.Has(Permissions.SalesCreate)) a.Require(Permissions.CustomersManage);
    }

    public static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    public async Task<List<AccountRow>> AccountsAsync(Actor actor, string? search, CancellationToken ct = default)
    {
        RequireRead(actor);
        var q = db.Customers.AsNoTracking().Where(c => c.CompanyId == actor.CompanyId && c.IsActive);
        if (PurchasingSupport.Clean(search, 100) is { } s)
        {
            var like = $"%{s}%";
            q = q.Where(c => EF.Functions.ILike(c.Name, like) || EF.Functions.ILike(c.Code, like));
        }
        var customers = await q.OrderBy(c => c.Name).Take(300).Select(c => new { c.Id, c.Code, c.Name }).ToListAsync(ct);
        var ids = customers.Select(c => c.Id).ToList();
        var contacts = await db.CustomerContacts.AsNoTracking().Where(x => ids.Contains(x.CustomerId) && x.IsActive)
            .Select(x => new { x.CustomerId, x.Name, x.IsPrimary }).ToListAsync(ct);
        var last = await db.CustomerActivities.AsNoTracking().Where(x => ids.Contains(x.CustomerId)).GroupBy(x => x.CustomerId)
            .Select(g => new { Id = g.Key, At = g.Max(x => x.ActivityAt) }).ToDictionaryAsync(x => x.Id, x => x.At, ct);
        var open = await db.CustomerActivities.AsNoTracking().Where(x => ids.Contains(x.CustomerId) && x.FollowUpOn != null && !x.FollowUpDone)
            .Select(x => new { x.CustomerId, Due = x.FollowUpOn!.Value }).ToListAsync(ct);
        var today = Today;
        return customers.Select(c =>
        {
            var cs = contacts.Where(x => x.CustomerId == c.Id).ToList();
            var fu = open.Where(x => x.CustomerId == c.Id).Select(x => x.Due).ToList();
            return new AccountRow(c.Id, c.Code, c.Name, cs.Count, cs.FirstOrDefault(x => x.IsPrimary)?.Name ?? cs.FirstOrDefault()?.Name,
                last.TryGetValue(c.Id, out var at) ? at : null, fu.Count, fu.Count(d => d < today), fu.Count > 0 ? fu.Min() : null);
        }).ToList();
    }

    public async Task<List<ContactView>> ContactsAsync(Actor actor, Guid? customerId, CancellationToken ct = default)
    {
        RequireRead(actor);
        var q = db.CustomerContacts.AsNoTracking().Where(x => x.CompanyId == actor.CompanyId);
        if (customerId is { } c) q = q.Where(x => x.CustomerId == c);
        var rows = await q.OrderByDescending(x => x.IsActive).ThenByDescending(x => x.IsPrimary).ThenBy(x => x.Name).Take(500).ToListAsync(ct);
        return await ContactViewsAsync(rows, ct);
    }

    public async Task<ContactView> SaveContactAsync(Actor actor, Guid? id, ContactInput input, CancellationToken ct = default)
    {
        RequireWrite(actor);
        await CustomerAsync(actor, input.CustomerId, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // One primary contact per customer: serialise saves on the customer.
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM customers WHERE id = {input.CustomerId} FOR UPDATE", ct);
        CustomerContact c;
        if (id is { } existing)
        {
            c = await db.CustomerContacts.FirstOrDefaultAsync(x => x.Id == existing && x.CompanyId == actor.CompanyId, ct) ?? throw new NotFoundException("Contact not found.");
            if (c.CustomerId != input.CustomerId) throw new BusinessRuleException("contact.customer_fixed", "A contact cannot move to another customer; add a new contact.");
        }
        else
        {
            c = new CustomerContact { CompanyId = actor.CompanyId, CustomerId = input.CustomerId };
            db.CustomerContacts.Add(c);
        }
        c.Name = PurchasingSupport.Clean(input.Name, 150) ?? throw new BusinessRuleException("validation", "Name is required.");
        c.Designation = PurchasingSupport.Clean(input.Designation, 100);
        c.Email = PurchasingSupport.Clean(input.Email, 200);
        c.Phone = PurchasingSupport.Clean(input.Phone, 30);
        c.Notes = PurchasingSupport.Clean(input.Notes, 1000);
        c.IsActive = input.IsActive;
        c.IsPrimary = input.IsPrimary && input.IsActive;
        if (c.IsPrimary)
        {
            var others = await db.CustomerContacts.Where(x => x.CustomerId == c.CustomerId && x.Id != c.Id && x.IsPrimary).ToListAsync(ct);
            foreach (var o in others) o.IsPrimary = false;
        }
        audit.Add(actor.CompanyId, id is null ? "crm_contact.created" : "crm_contact.updated", nameof(CustomerContact), c.Id,
            new { c.CustomerId, c.IsPrimary, c.IsActive });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ContactViewsAsync([c], ct))[0];
    }

    public async Task<List<ActivityView>> ActivitiesAsync(Actor actor, Guid? customerId, bool openFollowUpsOnly, CancellationToken ct = default)
    {
        RequireRead(actor);
        var q = db.CustomerActivities.AsNoTracking().Where(x => x.CompanyId == actor.CompanyId);
        if (customerId is { } c) q = q.Where(x => x.CustomerId == c);
        if (openFollowUpsOnly) q = q.Where(x => x.FollowUpOn != null && !x.FollowUpDone);
        var rows = openFollowUpsOnly
            ? await q.OrderBy(x => x.FollowUpOn).Take(500).ToListAsync(ct)
            : await q.OrderByDescending(x => x.ActivityAt).Take(500).ToListAsync(ct);
        return await ActivityViewsAsync(rows, ct);
    }

    public async Task<ActivityView> LogAsync(Actor actor, ActivityInput input, CancellationToken ct = default)
    {
        RequireWrite(actor);
        await CustomerAsync(actor, input.CustomerId, ct);
        if (!Enum.IsDefined(input.Kind)) throw new BusinessRuleException("validation", "Unknown activity type.");
        if (input.ContactId is { } contactId
            && !await db.CustomerContacts.AsNoTracking().AnyAsync(x => x.Id == contactId && x.CompanyId == actor.CompanyId && x.CustomerId == input.CustomerId, ct))
            throw new BusinessRuleException("activity.contact", "That contact is not a contact of this customer.");
        var at = input.ActivityAt.ToUniversalTime();
        if (at > DateTimeOffset.UtcNow.AddHours(1)) throw new BusinessRuleException("activity.future", "Log an activity after it happens; use the follow-up date to plan the next one.");
        var day = DateOnly.FromDateTime(at.UtcDateTime);
        if (input.FollowUpOn is { } fu && fu < day) throw new BusinessRuleException("activity.follow_up", "The follow-up date cannot be before the activity.");
        var a = new CustomerActivity
        {
            CompanyId = actor.CompanyId, CustomerId = input.CustomerId, ContactId = input.ContactId, Kind = input.Kind, ActivityAt = at,
            Subject = PurchasingSupport.Clean(input.Subject, 200) ?? throw new BusinessRuleException("validation", "Subject is required."),
            Notes = PurchasingSupport.Clean(input.Notes, 2000), FollowUpOn = input.FollowUpOn,
        };
        db.CustomerActivities.Add(a);
        audit.Add(actor.CompanyId, "crm_activity.logged", nameof(CustomerActivity), a.Id, new { a.CustomerId, a.Kind, a.FollowUpOn });
        await db.SaveChangesAsync(ct);
        return (await ActivityViewsAsync([a], ct))[0];
    }

    /// <summary>Closes the follow-up with its outcome. Repeating it on a closed follow-up returns it unchanged.</summary>
    public async Task<ActivityView> CompleteFollowUpAsync(Actor actor, Guid id, string outcome, CancellationToken ct = default)
    {
        RequireWrite(actor);
        var text = PurchasingSupport.Clean(outcome, 1000) ?? throw new BusinessRuleException("validation", "Record the outcome of the follow-up.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM customer_activities WHERE id = {id} FOR UPDATE", ct);
        var a = await db.CustomerActivities.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct) ?? throw new NotFoundException("Activity not found.");
        if (a.FollowUpOn is null) throw new BusinessRuleException("activity.no_follow_up", "This activity has no follow-up.");
        if (!a.FollowUpDone)
        {
            a.FollowUpDone = true; a.FollowUpDoneAt = DateTimeOffset.UtcNow; a.FollowUpDoneBy = actor.UserId; a.FollowUpOutcome = text;
            audit.Add(actor.CompanyId, "crm_activity.follow_up_done", nameof(CustomerActivity), a.Id, new { a.CustomerId });
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
        return (await ActivityViewsAsync([a], ct))[0];
    }

    private async Task CustomerAsync(Actor actor, Guid id, CancellationToken ct)
    {
        if (!await db.Customers.AsNoTracking().AnyAsync(c => c.Id == id && c.CompanyId == actor.CompanyId, ct))
            throw new BusinessRuleException("crm.customer", "Customer not found.");
    }

    private async Task<List<ContactView>> ContactViewsAsync(List<CustomerContact> rows, CancellationToken ct)
    {
        var ids = rows.Select(r => r.CustomerId).Distinct().ToList();
        var cust = await db.Customers.AsNoTracking().Where(c => ids.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => (c.Code, c.Name), ct);
        return rows.Select(r => new ContactView(r.Id, r.CustomerId, cust[r.CustomerId].Code, cust[r.CustomerId].Name, r.Name, r.Designation, r.Email, r.Phone,
            r.IsPrimary, r.IsActive, r.Notes, r.CreatedAt)).ToList();
    }

    private async Task<List<ActivityView>> ActivityViewsAsync(List<CustomerActivity> rows, CancellationToken ct)
    {
        var ids = rows.Select(r => r.CustomerId).Distinct().ToList();
        var contactIds = rows.Where(r => r.ContactId != null).Select(r => r.ContactId!.Value).Distinct().ToList();
        var cust = await db.Customers.AsNoTracking().Where(c => ids.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => (c.Code, c.Name), ct);
        var contacts = await db.CustomerContacts.AsNoTracking().Where(c => contactIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name, ct);
        var today = Today;
        return rows.Select(r => new ActivityView(r.Id, r.CustomerId, cust[r.CustomerId].Code, cust[r.CustomerId].Name, r.ContactId,
            r.ContactId is { } k ? contacts.GetValueOrDefault(k) : null, r.Kind, r.ActivityAt, r.Subject, r.Notes, r.FollowUpOn, r.FollowUpDone, r.FollowUpDoneAt,
            r.FollowUpOutcome, r.FollowUpOn is { } d && !r.FollowUpDone && d < today, r.CreatedBy, r.CreatedAt)).ToList();
    }
}
