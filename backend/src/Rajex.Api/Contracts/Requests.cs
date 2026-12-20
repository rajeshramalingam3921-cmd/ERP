using System.ComponentModel.DataAnnotations;
using Rajex.Domain.Accounting;

namespace Rajex.Api.Contracts;

public record LoginRequest([Required, EmailAddress, MaxLength(254)] string Email, [Required, MaxLength(128)] string Password, bool ReturnRefreshToken = false);
public record RefreshRequest([MaxLength(200)] string? RefreshToken);
public record DeviceBody(
    [Required, MinLength(8), MaxLength(64), RegularExpression("^[A-Za-z0-9_-]+$")] string InstallationId,
    [Required, MaxLength(100)] string DeviceName,
    [Required, RegularExpression("^(android|ios)$")] string Platform,
    [Required, MaxLength(20), RegularExpression(@"^\d+(\.\d+){0,2}([+-][0-9A-Za-z.-]*)?$")] string AppVersion);
public record MobileLoginRequest([Required, EmailAddress, MaxLength(254)] string Email, [Required, MaxLength(128)] string Password, [Required] DeviceBody Device);
public record MobileRefreshRequest([Required, MaxLength(200)] string RefreshToken, [MaxLength(20)] string? AppVersion);
public record ChangePasswordRequest([Required, MaxLength(128)] string CurrentPassword, [Required, MaxLength(128)] string NewPassword);

public record CreateCompanyBody(
    [Required, RegularExpression("^[A-Za-z0-9_-]{2,20}$")] string Code,
    [Required, MaxLength(200)] string Name,
    [MaxLength(200)] string? LegalName,
    [RegularExpression("^[0-9]{2}[A-Z0-9]{10}[0-9A-Z]{3}$", ErrorMessage = "GSTIN must be 15 characters.")] string? Gstin,
    [RegularExpression("^[A-Z]{5}[0-9]{4}[A-Z]$", ErrorMessage = "PAN must be 10 characters (AAAAA9999A).")] string? Pan,
    [RegularExpression("^[0-9]{2}$")] string? StateCode,
    [MaxLength(1000)] string? Address,
    [Range(1, 12)] int FinancialYearStartMonth = 4,
    DateOnly? FirstFinancialYearStart = null,
    bool RequireJournalApproval = true);

public record UpdateCompanyBody(
    [Required, MaxLength(200)] string Name, [MaxLength(200)] string? LegalName,
    [RegularExpression("^[0-9]{2}[A-Z0-9]{10}[0-9A-Z]{3}$", ErrorMessage = "GSTIN must be 15 characters.")] string? Gstin,
    [RegularExpression("^[A-Z]{5}[0-9]{4}[A-Z]$", ErrorMessage = "PAN must be 10 characters (AAAAA9999A).")] string? Pan,
    [RegularExpression("^[0-9]{2}$")] string? StateCode, [MaxLength(1000)] string? Address, bool RequireJournalApproval,
    bool? RequirePurchaseApproval = null, bool? RequirePaymentApproval = null, [Range(0, 100)] decimal? PurchasePriceTolerancePercent = null,
    bool? RequireSalesOrderApproval = null, Rajex.Domain.Inventory.ValuationMethod? InventoryValuationMethod = null, bool? RequireStockAdjustmentApproval = null,
    bool? HardStockReservations = null);

public record BranchBody([Required, RegularExpression("^[A-Za-z0-9_-]{1,10}$")] string Code, [Required, MaxLength(200)] string Name,
    [RegularExpression("^[0-9]{2}[A-Z0-9]{10}[0-9A-Z]{3}$", ErrorMessage = "GSTIN must be 15 characters.")] string? Gstin,
    [RegularExpression("^[0-9]{2}$")] string? StateCode, [MaxLength(1000)] string? Address, bool IsActive = true);

public record CodeNameBody([Required, RegularExpression("^[A-Za-z0-9_-]{1,20}$")] string Code, [Required, MaxLength(200)] string Name, bool IsActive = true);
public record CostCentreBody([Required, RegularExpression("^[A-Za-z0-9_-]{1,20}$")] string Code, [Required, MaxLength(200)] string Name, bool IsProfitCentre = false, bool IsActive = true,
    Guid? ProfitCentreId = null);

public record AccountBody([Required, RegularExpression("^[A-Za-z0-9._-]{1,20}$")] string Code, [Required, MaxLength(200)] string Name,
    AccountType Type, AccountSubtype Subtype, Guid? ParentId, bool IsGroup, [MaxLength(500)] string? Description, bool IsActive = true,
    CashFlowCategory? CashFlowCategory = null);

public record FinancialYearBody(DateOnly StartDate, DateOnly EndDate);

public record JournalLineBody(Guid AccountId, [Range(0, 9_999_999_999_999.99)] decimal Debit, [Range(0, 9_999_999_999_999.99)] decimal Credit,
    [MaxLength(500)] string? Description, Guid? CostCentreId, Rajex.Domain.Purchasing.PartyType? PartyType = null, Guid? PartyId = null, Guid? InternalOrderId = null);
public record JournalBody(Guid BranchId, DateOnly JournalDate, [Required, MaxLength(1000)] string Narration, [MaxLength(200)] string? Reference,
    JournalType Type, [Required, MinLength(2), MaxLength(500)] List<JournalLineBody> Lines, DateOnly? AutoReverseOn = null);
public record ReasonBody([Required, MaxLength(500)] string Reason);
public record ReverseBody(DateOnly ReversalDate, [Required, MaxLength(500)] string Reason);

public record RoleGrantBody(Guid RoleId, Guid? BranchId);
public record AddUserBody([Required, EmailAddress, MaxLength(254)] string Email, [Required, MaxLength(200)] string FullName,
    [MaxLength(128)] string? InitialPassword, [Required, MinLength(1)] List<RoleGrantBody> Roles);
public record SetRolesBody([Required, MinLength(1)] List<RoleGrantBody> Roles);
public record RoleBody([Required, MaxLength(100)] string Name, [MaxLength(500)] string? Description, [Range(0, 9_999_999_999_999.99)] decimal? ApprovalLimit,
    [Required] List<string> Permissions);

public record AutoReversalRunBody(DateOnly? AsOf);
