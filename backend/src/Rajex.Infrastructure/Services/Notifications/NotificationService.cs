using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Notifications;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services.Notifications;

public record NotificationView(Guid Id, NotificationKind Kind, string Event, [property: ServerText(Notice = true)] string Title, [property: ServerText(Notice = true)] string? Body, string? Link, DateTimeOffset CreatedAt,
    DateTimeOffset? ReadAt, DateTimeOffset? ResolvedAt);
public record NotificationList(Paged<NotificationView> Page, int Unread);
public record NotificationSummary(int Unread, int OpenRequests, IReadOnlyList<NotificationView> Latest);
public record EmailChannelView(bool Configured, string Provider);
public record EmailOutboxView(int Pending, int Sent, int Failed, string? LastError);
public record NotificationSettingsView(bool EmailEnabled, string Email, EmailChannelView Channel, EmailOutboxView? Outbox);
public record NotificationSettingsInput(bool EmailEnabled);

/// <summary>A user's own notifications in one company. Nobody can read or change another user's notifications.</summary>
public class NotificationService(RajexDbContext db, IEmailSender email)
{
    private IQueryable<Notification> Mine(Actor actor) => db.Notifications.Where(n => n.UserId == actor.UserId && n.CompanyId == actor.CompanyId);
    private static readonly System.Linq.Expressions.Expression<Func<Notification, NotificationView>> View =
        n => new NotificationView(n.Id, n.Kind, n.Event, n.Title, n.Body, n.Link, n.CreatedAt, n.ReadAt, n.ResolvedAt);

    public async Task<NotificationList> ListAsync(Actor actor, bool unreadOnly, PageRequest page, CancellationToken ct = default)
    {
        var q = Mine(actor).AsNoTracking();
        if (unreadOnly) q = q.Where(n => n.ReadAt == null && n.ResolvedAt == null);
        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(n => n.CreatedAt).ThenBy(n => n.Id).Skip(page.Skip).Take(page.SafeSize).Select(View).ToListAsync(ct);
        var unread = await Mine(actor).CountAsync(n => n.ReadAt == null && n.ResolvedAt == null, ct);
        return new NotificationList(new Paged<NotificationView>(items, page.SafePage, page.SafeSize, total), unread);
    }

    public async Task<NotificationSummary> SummaryAsync(Actor actor, CancellationToken ct = default)
    {
        var open = Mine(actor).AsNoTracking().Where(n => n.ReadAt == null && n.ResolvedAt == null);
        var unread = await open.CountAsync(ct);
        var requests = await Mine(actor).CountAsync(n => n.ResolvedAt == null && n.Kind != NotificationKind.Decision && n.EntityType != null && n.Event != "stock.low", ct);
        var latest = await open.OrderByDescending(n => n.CreatedAt).Take(5).Select(View).ToListAsync(ct);
        return new NotificationSummary(unread, requests, latest);
    }

    public async Task MarkReadAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        var n = await Mine(actor).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Notification not found.");
        n.ReadAt ??= DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
    }

    public async Task<int> MarkAllReadAsync(Actor actor, CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;
        return await Mine(actor).Where(n => n.ReadAt == null).ExecuteUpdateAsync(s => s.SetProperty(n => n.ReadAt, now), ct);
    }

    public async Task<NotificationSettingsView> SettingsAsync(Actor actor, CancellationToken ct = default)
    {
        var s = await db.UserNotificationSettings.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == actor.UserId, ct);
        var address = await db.Users.AsNoTracking().Where(u => u.Id == actor.UserId).Select(u => u.Email).FirstAsync(ct);
        EmailOutboxView? outbox = null;
        if (actor.Has(Permissions.UsersManage))
        {
            var counts = await db.EmailMessages.AsNoTracking().Where(m => m.CompanyId == actor.CompanyId).GroupBy(m => m.Status)
                .Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
            var lastError = await db.EmailMessages.AsNoTracking().Where(m => m.CompanyId == actor.CompanyId && m.LastError != null)
                .OrderByDescending(m => m.CreatedAt).Select(m => m.LastError).FirstOrDefaultAsync(ct);
            outbox = new EmailOutboxView(counts.GetValueOrDefault(EmailStatus.Pending), counts.GetValueOrDefault(EmailStatus.Sent),
                counts.GetValueOrDefault(EmailStatus.Failed), lastError);
        }
        return new NotificationSettingsView(s?.EmailEnabled ?? false, address, new EmailChannelView(email.IsConfigured, email.Name), outbox);
    }

    public async Task<NotificationSettingsView> UpdateSettingsAsync(Actor actor, NotificationSettingsInput input, CancellationToken ct = default)
    {
        var s = await db.UserNotificationSettings.FirstOrDefaultAsync(x => x.UserId == actor.UserId, ct);
        if (s is null) db.UserNotificationSettings.Add(s = new UserNotificationSettings { UserId = actor.UserId });
        s.EmailEnabled = input.EmailEnabled;
        s.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        return await SettingsAsync(actor, ct);
    }
}
