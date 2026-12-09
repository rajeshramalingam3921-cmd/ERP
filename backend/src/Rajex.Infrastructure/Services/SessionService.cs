using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services;

public record SessionView(Guid Id, string Client, string DeviceName, string? Platform, string? AppVersion, DateTimeOffset CreatedAt,
    DateTimeOffset LastSeenAt, string? LastIp, DateTimeOffset ExpiresAt, bool Current);

/// <summary>Signed-in devices and browsers: listing, revocation, and the check behind every access token.</summary>
public class SessionService(RajexDbContext db, AuditWriter audit, IMemoryCache cache)
{
    /// <summary>
    /// How long a "session is active" answer may be reused. Bounds how long an access token keeps working after its session
    /// is revoked on another API instance; on the instance that revoked it the answer is dropped at once.
    /// </summary>
    public static readonly TimeSpan CheckCacheTime = TimeSpan.FromSeconds(10);

    private static string Key(Guid id) => $"session-active:{id}";

    public static IQueryable<UserSession> Live(IQueryable<UserSession> q, DateTimeOffset now) => q.Where(s => s.RevokedAt == null && s.ExpiresAt > now);

    public async Task<List<SessionView>> ListAsync(Guid userId, Guid? currentSessionId, CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;
        var rows = await Live(db.UserSessions.AsNoTracking(), now).Where(s => s.UserId == userId)
            .OrderByDescending(s => s.LastSeenAt).ToListAsync(ct);
        return rows.Select(s => new SessionView(s.Id, s.Client.ToString().ToLowerInvariant(), s.DeviceName, s.Platform, s.AppVersion, s.CreatedAt,
            s.LastSeenAt, s.LastIp, s.ExpiresAt, s.Id == currentSessionId)).ToList();
    }

    /// <summary>Ends one of the user's own sessions (a lost phone, a shared computer).</summary>
    public async Task RevokeOwnAsync(Guid userId, Guid sessionId, CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;
        var s = await Live(db.UserSessions, now).FirstOrDefaultAsync(x => x.Id == sessionId && x.UserId == userId, ct)
            ?? throw new NotFoundException("Session not found or already ended.");
        await RevokeAsync(db.UserSessions.Where(x => x.Id == s.Id), "revoked by user", ct);
        audit.Add(null, "auth.session_revoked", nameof(UserSession), s.Id, new { s.DeviceName, client = s.Client.ToString() }, userId);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Ends every session of the user except <paramref name="keep"/>. Returns the number ended.</summary>
    public async Task<int> RevokeAllAsync(Guid userId, Guid? keep, string reason, CancellationToken ct = default) =>
        await RevokeAsync(db.UserSessions.Where(s => s.UserId == userId && s.Id != keep), reason, ct);

    /// <summary>Revokes the live sessions in <paramref name="sessions"/> and all their refresh tokens. No audit entry; callers add one.</summary>
    public async Task<int> RevokeAsync(IQueryable<UserSession> sessions, string reason, CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;
        var ids = await sessions.Where(s => s.RevokedAt == null).Select(s => s.Id).ToListAsync(ct);
        if (ids.Count == 0) return 0;
        await db.UserSessions.Where(s => ids.Contains(s.Id) && s.RevokedAt == null)
            .ExecuteUpdateAsync(u => u.SetProperty(s => s.RevokedAt, now).SetProperty(s => s.RevokedReason, reason), ct);
        await db.RefreshTokens.Where(t => ids.Contains(t.FamilyId) && t.RevokedAt == null)
            .ExecuteUpdateAsync(u => u.SetProperty(t => t.RevokedAt, now).SetProperty(t => t.RevokedReason, reason), ct);
        foreach (var id in ids) cache.Remove(Key(id));
        return ids.Count;
    }

    /// <summary>True while the session is live and its user active. Checked for every request carrying an access token.</summary>
    public async Task<bool> IsActiveAsync(Guid sessionId, CancellationToken ct = default)
    {
        if (cache.TryGetValue(Key(sessionId), out bool active)) return active;
        var now = DateTimeOffset.UtcNow;
        active = await (from s in db.UserSessions.AsNoTracking() join u in db.Users on s.UserId equals u.Id
                        where s.Id == sessionId && s.RevokedAt == null && s.ExpiresAt > now && u.IsActive select s.Id).AnyAsync(ct);
        cache.Set(Key(sessionId), active, CheckCacheTime);
        return active;
    }
}
