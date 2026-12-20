using Rajex.Domain.Accounting;

namespace Rajex.Api.Contracts;

public record UserInfo(Guid Id, string Email, string FullName, bool IsSystemAdmin);
public record AuthResponse(string AccessToken, DateTimeOffset ExpiresAt, UserInfo User, string? RefreshToken = null);
public record MobileAuthResponse(string AccessToken, DateTimeOffset ExpiresAt, string RefreshToken, DateTimeOffset RefreshTokenExpiresAt, Guid SessionId, UserInfo User);
public record MobileConfigResponse(string? MinimumAppVersion, int AccessTokenMinutes, int SessionDays, DateTimeOffset ServerTime,
    bool RequireAppLock, int AppLockMinutes, bool AllowScreenshots);
public record CompanyMembership(Guid Id, string Code, string Name, IReadOnlyCollection<string> Permissions, bool AllBranches);
public record MeResponse(UserInfo User, IReadOnlyList<CompanyMembership> Companies);

public record JournalLineView(Guid Id, int LineNo, Guid AccountId, string AccountCode, string AccountName, Guid? CostCentreId, decimal Debit, decimal Credit, string? Description,
    Rajex.Domain.Purchasing.PartyType? PartyType = null, Guid? PartyId = null, string? PartyName = null, Guid? InternalOrderId = null);
public record JournalView(Guid Id, string? Number, Guid BranchId, string BranchCode, DateOnly JournalDate, JournalType Type, JournalStatus Status,
    string Narration, string? Reference, string SourceType, Guid? SourceId, decimal TotalDebit, decimal TotalCredit,
    Guid? ReversalOfId, Guid? ReversedById, string? RejectionReason,
    Guid? CreatedBy, string? CreatedByName, DateTimeOffset CreatedAt, Guid? SubmittedBy, DateTimeOffset? SubmittedAt,
    Guid? ApprovedBy, string? ApprovedByName, DateTimeOffset? ApprovedAt, Guid? PostedBy, string? PostedByName, DateTimeOffset? PostedAt,
    IReadOnlyList<JournalLineView> Lines, DateOnly? AutoReverseOn = null);
public record JournalSummary(Guid Id, string? Number, Guid BranchId, DateOnly JournalDate, JournalType Type, JournalStatus Status, string Narration,
    string? Reference, decimal TotalDebit, Guid? CreatedBy, DateTimeOffset CreatedAt);
