using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Ehs;
using Rajex.Domain.Identity;
using Rajex.Domain.Organization;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services.Ehs;

// ------------------------------------------------------------------ DTOs: Incidents & Near-Misses

public record ReportIncidentInput(
    Guid? BranchId,
    IncidentKind Kind,
    DateTimeOffset? OccurredAt,
    [Required, MaxLength(160)] string Location,
    IncidentSeverity Severity,
    bool InjuryReported,
    bool PropertyDamage,
    bool IsConfidential,
    [Required, MaxLength(200)] string Title,
    [Required, MaxLength(2000)] string Description,
    [MaxLength(2000)] string? ConfidentialInjuryDetails = null);

public record InvestigateIncidentInput(
    [MaxLength(1500)] string? RootCause,
    [MaxLength(2000)] string? InvestigationNotes,
    bool AssignAction = false,
    IncidentStatus? Status = null,
    [MaxLength(2000)] string? ConfidentialInjuryDetails = null);

public record CloseIncidentInput(
    [MaxLength(1500)] string? RootCause = null,
    [MaxLength(2000)] string? ClosureNotes = null);

public record SafetyIncidentView(
    Guid Id,
    Guid BranchId,
    string BranchCode,
    string BranchName,
    string Number,
    IncidentKind Kind,
    DateTimeOffset OccurredAt,
    string Location,
    IncidentSeverity Severity,
    bool InjuryReported,
    bool PropertyDamage,
    bool IsConfidential,
    bool ConfidentialRedacted,
    string Title,
    string Description,
    string? ConfidentialInjuryDetails,
    string? RootCause,
    string? InvestigationNotes,
    IncidentStatus Status,
    Guid? ClosedBy,
    DateTimeOffset? ClosedAt,
    DateTimeOffset CreatedAt,
    Guid? CreatedBy);

// ------------------------------------------------------------------ DTOs: Hazards & 5x5 Risk Matrix

public record HazardRiskInput(
    Guid? BranchId,
    [MaxLength(40)] string? Code,
    [Required, MaxLength(140)] string Area,
    [Required, MaxLength(300)] string Hazard,
    [Range(1, 5)] int Likelihood,
    [Range(1, 5)] int Severity,
    [MaxLength(1500)] string? Controls,
    [Range(1, 5)] int? ResidualLikelihood,
    [Range(1, 5)] int? ResidualSeverity,
    DateOnly? ReviewDueDate,
    HazardStatus Status = HazardStatus.Open);

public record HazardRiskView(
    Guid Id,
    Guid BranchId,
    string BranchCode,
    string BranchName,
    string Code,
    string Area,
    string Hazard,
    int Likelihood,
    int Severity,
    int InherentScore,
    string InherentLevel,
    string? Controls,
    int ResidualLikelihood,
    int ResidualSeverity,
    int ResidualScore,
    string ResidualLevel,
    DateOnly? ReviewDueDate,
    bool ReviewOverdue,
    HazardStatus Status,
    DateTimeOffset CreatedAt);

// ------------------------------------------------------------------ DTOs: Safety Inspections

public record InspectionChecklistItem(
    [Required, MaxLength(120)] string Item,
    bool Passed,
    [MaxLength(120)] string? Notes = null);

public record ScheduleInspectionInput(
    Guid? BranchId,
    [Required, MaxLength(200)] string Title,
    [Required, MaxLength(140)] string Area,
    DateOnly ScheduledDate,
    [MaxLength(120)] string? InspectorName,
    List<InspectionChecklistItem>? Checklist = null);

public record CompleteInspectionInput(
    DateOnly? CompletedDate,
    [MaxLength(120)] string? InspectorName,
    List<InspectionChecklistItem>? Checklist,
    [MaxLength(2000)] string? Findings,
    bool? Passed);

public record SafetyInspectionView(
    Guid Id,
    Guid BranchId,
    string BranchCode,
    string BranchName,
    string Number,
    string Title,
    string Area,
    DateOnly ScheduledDate,
    DateOnly? CompletedDate,
    string? InspectorName,
    string ChecklistJson,
    IReadOnlyList<InspectionChecklistItem> Checklist,
    string? Findings,
    bool? Passed,
    SafetyInspectionStatus Status,
    DateTimeOffset CreatedAt);

// ------------------------------------------------------------------ DTOs: EHS CAPA

public record CreateCapaInput(
    Guid? BranchId,
    EhsCapaType ActionType,
    Guid? IncidentId,
    Guid? InspectionId,
    Guid? HazardId,
    [Required, MaxLength(200)] string Title,
    [Required, MaxLength(2000)] string Description,
    [Required, MaxLength(120)] string OwnerName,
    DateOnly DueDate,
    IncidentSeverity Priority = IncidentSeverity.Medium,
    bool StartImmediately = false);

public record CompleteCapaInput(
    [Required, MaxLength(1500)] string CompletionNotes);

public record VerifyCapaInput(
    bool Approved = true,
    [MaxLength(1500)] string? VerificationNotes = null);

public record EhsCapaView(
    Guid Id,
    Guid BranchId,
    string BranchCode,
    string BranchName,
    string Number,
    EhsCapaType ActionType,
    Guid? IncidentId,
    string? IncidentNumber,
    Guid? InspectionId,
    string? InspectionNumber,
    Guid? HazardId,
    string? HazardCode,
    string Title,
    string Description,
    string OwnerName,
    DateOnly DueDate,
    IncidentSeverity Priority,
    EhsCapaStatus Status,
    bool IsOverdue,
    int DaysOverdue,
    string? CompletionNotes,
    string? VerificationNotes,
    Guid? VerifiedBy,
    DateTimeOffset? VerifiedAt,
    Guid? CreatedBy,
    DateTimeOffset CreatedAt);

// ------------------------------------------------------------------ DTOs: Environmental Permits

public record EnvironmentalPermitInput(
    Guid? BranchId,
    [MaxLength(60)] string? PermitNumber,
    [Required, MaxLength(200)] string Name,
    [Required, MaxLength(160)] string Authority,
    EnvironmentalCategory Category,
    DateOnly IssueDate,
    DateOnly ExpiryDate,
    [MaxLength(1000)] string? MeasurementSummary,
    PermitStatus Status = PermitStatus.Active,
    [MaxLength(1000)] string? Notes = null);

public record EnvironmentalPermitView(
    Guid Id,
    Guid BranchId,
    string BranchCode,
    string BranchName,
    string PermitNumber,
    string Name,
    string Authority,
    EnvironmentalCategory Category,
    DateOnly IssueDate,
    DateOnly ExpiryDate,
    string? MeasurementSummary,
    PermitStatus Status,
    string ExpiryAlert,
    int DaysUntilExpiry,
    string? Notes,
    DateTimeOffset CreatedAt);

// ------------------------------------------------------------------ DTOs: Dashboard

public record EhsCountBucket(string Key, int Count);

public record EhsMonthlyTrendPoint(
    string Month,
    int SafetyIncidents,
    int NearMisses,
    int EnvironmentalIncidents,
    int Total);

public record EhsDashboardView(
    int TotalIncidents,
    int OpenIncidents,
    int NearMissCount,
    int ConfidentialIncidents,
    int OpenCapas,
    int OverdueCapas,
    int VerificationPendingCapas,
    int TotalHazards,
    int HighRiskHazards,
    int OverdueHazardReviews,
    int TotalInspections,
    int ScheduledInspections,
    int ActionRequiredInspections,
    decimal? InspectionPassRatePercent,
    int ActivePermits,
    int ExpiringSoonPermits,
    int ExpiredPermits,
    IReadOnlyList<EhsCountBucket> IncidentsByKind,
    IReadOnlyList<EhsCountBucket> IncidentsBySeverity,
    IReadOnlyList<EhsCountBucket> IncidentsByStatus,
    IReadOnlyList<EhsMonthlyTrendPoint> MonthlyTrend);

/// <summary>
/// Module 16 — Environment, Health &amp; Safety (EHS): safety incidents &amp; near-misses (with confidential injury redaction),
/// 5x5 hazard risk matrix, workplace safety inspections, CAPA lifecycle with maker-checker verification, environmental permits,
/// and compliance dashboard.
/// </summary>
public class EhsService(RajexDbContext db, AuditWriter audit)
{
    private const int ChecklistColumnMaxLength = 200;

    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private sealed class CompactChecklistEntry
    {
        [JsonPropertyName("i")] public string I { get; set; } = "";
        [JsonPropertyName("p")] public bool P { get; set; }
        [JsonPropertyName("n")] public string? N { get; set; }
    }

    // ------------------------------------------------------------------ Dashboard

    public async Task<EhsDashboardView> GetDashboardAsync(Actor actor, Guid? branchId, CancellationToken ct = default)
    {
        actor.Require(Permissions.EhsView);
        if (branchId is { } bid) actor.RequireBranch(bid);

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var soonCutoff = today.AddDays(30);

        var incQ = ApplyScope(db.SafetyIncidents.AsNoTracking(), actor, branchId);
        var hazQ = ApplyScope(db.HazardRisks.AsNoTracking(), actor, branchId);
        var inspQ = ApplyScope(db.SafetyInspections.AsNoTracking(), actor, branchId);
        var capaQ = ApplyScope(db.EhsCapas.AsNoTracking(), actor, branchId);
        var permQ = ApplyScope(db.EnvironmentalPermits.AsNoTracking(), actor, branchId);

        var incidents = await incQ.Select(x => new { x.Kind, x.Severity, x.Status, x.IsConfidential, x.OccurredAt }).ToListAsync(ct);
        var hazards = await hazQ.Select(x => new { x.Status, x.ResidualLikelihood, x.ResidualSeverity, x.ReviewDueDate }).ToListAsync(ct);
        var inspections = await inspQ.Select(x => new { x.Status, x.Passed }).ToListAsync(ct);
        var capas = await capaQ.Select(x => new { x.Status, x.DueDate }).ToListAsync(ct);
        var permits = await permQ.Select(x => new { x.Status, x.ExpiryDate }).ToListAsync(ct);

        var byKind = Enum.GetValues<IncidentKind>()
            .Select(k => new EhsCountBucket(k.ToString(), incidents.Count(x => x.Kind == k)))
            .ToList();
        var bySeverity = Enum.GetValues<IncidentSeverity>()
            .Select(s => new EhsCountBucket(s.ToString(), incidents.Count(x => x.Severity == s)))
            .ToList();
        var byStatus = Enum.GetValues<IncidentStatus>()
            .Select(s => new EhsCountBucket(s.ToString(), incidents.Count(x => x.Status == s)))
            .ToList();

        var evaluatedInspections = inspections.Where(i => i.Status != SafetyInspectionStatus.Scheduled && i.Passed.HasValue).ToList();
        decimal? passRate = evaluatedInspections.Count == 0
            ? null
            : Math.Round(100m * evaluatedInspections.Count(i => i.Passed == true) / evaluatedInspections.Count, 1);

        var expiringSoon = permits.Count(p => ClassifyPermitExpiry(p.Status, p.ExpiryDate, today, soonCutoff) == "ExpiringSoon");
        var expired = permits.Count(p => ClassifyPermitExpiry(p.Status, p.ExpiryDate, today, soonCutoff) == "Expired");

        var currentMonth = new DateOnly(today.Year, today.Month, 1);
        var trend = new List<EhsMonthlyTrendPoint>(6);
        for (var offset = 5; offset >= 0; offset--)
        {
            var m = currentMonth.AddMonths(-offset);
            var key = $"{m.Year:0000}-{m.Month:00}";
            var inMonth = incidents.Where(i => i.OccurredAt.UtcDateTime.Year == m.Year && i.OccurredAt.UtcDateTime.Month == m.Month).ToList();
            trend.Add(new EhsMonthlyTrendPoint(
                key,
                inMonth.Count(i => i.Kind == IncidentKind.SafetyIncident),
                inMonth.Count(i => i.Kind == IncidentKind.NearMiss),
                inMonth.Count(i => i.Kind == IncidentKind.EnvironmentalIncident),
                inMonth.Count));
        }

        return new EhsDashboardView(
            TotalIncidents: incidents.Count,
            OpenIncidents: incidents.Count(i => i.Status != IncidentStatus.Closed),
            NearMissCount: incidents.Count(i => i.Kind == IncidentKind.NearMiss),
            ConfidentialIncidents: incidents.Count(i => i.IsConfidential),
            OpenCapas: capas.Count(c => c.Status != EhsCapaStatus.Closed),
            OverdueCapas: capas.Count(c => c.Status != EhsCapaStatus.Closed && c.DueDate < today),
            VerificationPendingCapas: capas.Count(c => c.Status == EhsCapaStatus.VerificationPending),
            TotalHazards: hazards.Count,
            HighRiskHazards: hazards.Count(h => h.Status != HazardStatus.Closed && h.ResidualLikelihood * h.ResidualSeverity >= 12),
            OverdueHazardReviews: hazards.Count(h => h.Status != HazardStatus.Closed && h.ReviewDueDate is { } d && d < today),
            TotalInspections: inspections.Count,
            ScheduledInspections: inspections.Count(i => i.Status == SafetyInspectionStatus.Scheduled),
            ActionRequiredInspections: inspections.Count(i => i.Status == SafetyInspectionStatus.ActionRequired),
            InspectionPassRatePercent: passRate,
            ActivePermits: permits.Count(p => p.Status != PermitStatus.Closed),
            ExpiringSoonPermits: expiringSoon,
            ExpiredPermits: expired,
            IncidentsByKind: byKind,
            IncidentsBySeverity: bySeverity,
            IncidentsByStatus: byStatus,
            MonthlyTrend: trend);
    }

    // ------------------------------------------------------------------ Incidents & Near-Misses

    public async Task<List<SafetyIncidentView>> ListIncidentsAsync(
        Actor actor,
        IncidentKind? kind,
        IncidentSeverity? severity,
        IncidentStatus? status,
        Guid? branchId,
        string? search,
        CancellationToken ct = default)
    {
        actor.Require(Permissions.EhsView);
        if (branchId is { } bid) actor.RequireBranch(bid);

        var q = ApplyScope(db.SafetyIncidents.AsNoTracking(), actor, branchId);
        if (kind is { } k) q = q.Where(x => x.Kind == k);
        if (severity is { } sev) q = q.Where(x => x.Severity == sev);
        if (status is { } st) q = q.Where(x => x.Status == st);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            q = q.Where(x => EF.Functions.ILike(x.Number, $"%{term}%")
                || EF.Functions.ILike(x.Title, $"%{term}%")
                || EF.Functions.ILike(x.Location, $"%{term}%"));
        }

        var list = await q.OrderByDescending(x => x.OccurredAt).ThenByDescending(x => x.CreatedAt).ToListAsync(ct);
        var branches = await BranchMapAsync(actor.CompanyId, ct);
        var canSeeConfidential = actor.Has(Permissions.EhsApprove);
        return list.Select(x => ToIncidentView(x, branches, canSeeConfidential)).ToList();
    }

    public async Task<SafetyIncidentView> GetIncidentAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.EhsView);
        var inc = await db.SafetyIncidents.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Safety incident not found.");
        actor.RequireBranch(inc.BranchId);
        var branches = await BranchMapAsync(actor.CompanyId, ct);
        return ToIncidentView(inc, branches, actor.Has(Permissions.EhsApprove));
    }

    public async Task<SafetyIncidentView> ReportIncidentAsync(Actor actor, ReportIncidentInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.EhsManage);
        if (!Enum.IsDefined(input.Kind)) throw new BusinessRuleException("ehs.incident_kind", "Invalid incident kind.");
        if (!Enum.IsDefined(input.Severity)) throw new BusinessRuleException("ehs.incident_severity", "Invalid incident severity.");

        var title = Clean(input.Title, 200) ?? throw new BusinessRuleException("ehs.incident_title", "Incident title is required.");
        var location = Clean(input.Location, 160) ?? throw new BusinessRuleException("ehs.incident_location", "Location is required.");
        var description = Clean(input.Description, 2000) ?? throw new BusinessRuleException("ehs.incident_description", "Description is required.");
        var confidentialDetails = Clean(input.ConfidentialInjuryDetails, 2000);

        var branch = await ResolveBranchAsync(actor, input.BranchId, ct);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var number = await NextNumberAsync(actor.CompanyId, "INC", db.SafetyIncidents.Where(x => x.CompanyId == actor.CompanyId).Select(x => x.Number), ct);

        var entity = new SafetyIncident
        {
            CompanyId = actor.CompanyId,
            BranchId = branch.Id,
            Number = number,
            Kind = input.Kind,
            OccurredAt = input.OccurredAt ?? DateTimeOffset.UtcNow,
            Location = location,
            Severity = input.Severity,
            InjuryReported = input.InjuryReported,
            PropertyDamage = input.PropertyDamage,
            IsConfidential = input.IsConfidential,
            Title = title,
            Description = description,
            ConfidentialInjuryDetails = confidentialDetails,
            Status = IncidentStatus.Reported,
            CreatedBy = actor.UserId,
        };
        db.SafetyIncidents.Add(entity);
        audit.Add(actor.CompanyId, "ehs.incident.reported", nameof(SafetyIncident), entity.Id, new
        {
            entity.Number,
            Kind = entity.Kind.ToString(),
            Severity = entity.Severity.ToString(),
            entity.Location,
            entity.InjuryReported,
            entity.PropertyDamage,
            entity.IsConfidential,
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        var branches = new Dictionary<Guid, (string Code, string Name)> { [branch.Id] = (branch.Code, branch.Name) };
        return ToIncidentView(entity, branches, actor.Has(Permissions.EhsApprove));
    }

    public async Task<SafetyIncidentView> InvestigateIncidentAsync(Actor actor, Guid id, InvestigateIncidentInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.EhsManage);
        var entity = await db.SafetyIncidents.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Safety incident not found.");
        actor.RequireBranch(entity.BranchId);

        if (entity.Status == IncidentStatus.Closed)
            throw new BusinessRuleException("ehs.incident_closed", "Closed incidents cannot be modified.");

        var nextStatus = input.Status ?? (input.AssignAction ? IncidentStatus.ActionAssigned : IncidentStatus.UnderInvestigation);
        if (!Enum.IsDefined(nextStatus) || nextStatus == IncidentStatus.Closed || nextStatus == IncidentStatus.Reported)
            throw new BusinessRuleException("ehs.incident_status", "Investigation status must be UnderInvestigation or ActionAssigned.");

        if (input.RootCause is not null) entity.RootCause = Clean(input.RootCause, 1500);
        if (input.InvestigationNotes is not null) entity.InvestigationNotes = Clean(input.InvestigationNotes, 2000);
        if (input.ConfidentialInjuryDetails is not null)
        {
            if (entity.IsConfidential && !actor.Has(Permissions.EhsApprove))
                throw new ForbiddenException("Confidential injury details require 'ehs.approve' to view or edit.");
            entity.ConfidentialInjuryDetails = Clean(input.ConfidentialInjuryDetails, 2000);
        }

        entity.Status = nextStatus;
        audit.Add(actor.CompanyId, "ehs.incident.investigated", nameof(SafetyIncident), entity.Id, new
        {
            entity.Number,
            Status = entity.Status.ToString(),
            HasRootCause = !string.IsNullOrWhiteSpace(entity.RootCause),
        });
        await db.SaveChangesAsync(ct);

        var branches = await BranchMapAsync(actor.CompanyId, ct);
        return ToIncidentView(entity, branches, actor.Has(Permissions.EhsApprove));
    }

    public async Task<SafetyIncidentView> CloseIncidentAsync(Actor actor, Guid id, CloseIncidentInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.EhsApprove);
        var entity = await db.SafetyIncidents.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Safety incident not found.");
        actor.RequireBranch(entity.BranchId);

        if (entity.Status == IncidentStatus.Closed)
            throw new BusinessRuleException("ehs.incident_already_closed", "Safety incident is already closed.");

        if (!string.IsNullOrWhiteSpace(input.RootCause))
            entity.RootCause = Clean(input.RootCause, 1500);
        if (!string.IsNullOrWhiteSpace(input.ClosureNotes))
        {
            var note = Clean(input.ClosureNotes, 1500);
            entity.InvestigationNotes = string.IsNullOrWhiteSpace(entity.InvestigationNotes)
                ? note
                : Clean($"{entity.InvestigationNotes}\nClosure: {note}", 2000);
        }

        entity.Status = IncidentStatus.Closed;
        entity.ClosedBy = actor.UserId;
        entity.ClosedAt = DateTimeOffset.UtcNow;

        audit.Add(actor.CompanyId, "ehs.incident.closed", nameof(SafetyIncident), entity.Id, new
        {
            entity.Number,
            ClosedBy = actor.UserId,
        });
        await db.SaveChangesAsync(ct);

        var branches = await BranchMapAsync(actor.CompanyId, ct);
        return ToIncidentView(entity, branches, actor.Has(Permissions.EhsApprove));
    }

    // ------------------------------------------------------------------ Hazards & 5x5 Risk Matrix

    public async Task<List<HazardRiskView>> ListHazardsAsync(
        Actor actor,
        HazardStatus? status,
        Guid? branchId,
        bool? highRiskOnly,
        bool? overdueOnly,
        CancellationToken ct = default)
    {
        actor.Require(Permissions.EhsView);
        if (branchId is { } bid) actor.RequireBranch(bid);

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var q = ApplyScope(db.HazardRisks.AsNoTracking(), actor, branchId);
        if (status is { } st) q = q.Where(x => x.Status == st);

        var list = await q.OrderByDescending(x => x.ResidualLikelihood * x.ResidualSeverity).ThenBy(x => x.Code).ToListAsync(ct);
        var branches = await BranchMapAsync(actor.CompanyId, ct);
        var views = list.Select(h => ToHazardView(h, branches, today));
        if (highRiskOnly == true) views = views.Where(v => v.Status != HazardStatus.Closed && v.ResidualScore >= 12);
        if (overdueOnly == true) views = views.Where(v => v.ReviewOverdue);
        return views.ToList();
    }

    public async Task<HazardRiskView> SaveHazardAsync(Actor actor, Guid? id, HazardRiskInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.EhsManage);
        if (!Enum.IsDefined(input.Status)) throw new BusinessRuleException("ehs.hazard_status", "Invalid hazard status.");
        var area = Clean(input.Area, 140) ?? throw new BusinessRuleException("ehs.hazard_area", "Area is required.");
        var hazard = Clean(input.Hazard, 300) ?? throw new BusinessRuleException("ehs.hazard_description", "Hazard description is required.");
        var controls = Clean(input.Controls, 1500);

        var resLikelihood = input.ResidualLikelihood ?? input.Likelihood;
        var resSeverity = input.ResidualSeverity ?? input.Severity;
        ValidateRiskDimension(input.Likelihood, "Likelihood");
        ValidateRiskDimension(input.Severity, "Severity");
        ValidateRiskDimension(resLikelihood, "Residual likelihood");
        ValidateRiskDimension(resSeverity, "Residual severity");

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        HazardRisk entity;
        string action;

        if (id is null)
        {
            var branch = await ResolveBranchAsync(actor, input.BranchId, ct);
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var code = Clean(input.Code, 40)?.ToUpperInvariant();
            if (string.IsNullOrEmpty(code))
            {
                code = await NextNumberAsync(actor.CompanyId, "HAZ", db.HazardRisks.Where(x => x.CompanyId == actor.CompanyId).Select(x => x.Code), ct);
            }
            else if (await db.HazardRisks.AnyAsync(x => x.CompanyId == actor.CompanyId && x.Code == code, ct))
            {
                throw new ConflictException("ehs.hazard_duplicate_code", $"Hazard code '{code}' already exists.");
            }

            entity = new HazardRisk
            {
                CompanyId = actor.CompanyId,
                BranchId = branch.Id,
                Code = code,
                Area = area,
                Hazard = hazard,
                Likelihood = input.Likelihood,
                Severity = input.Severity,
                Controls = controls,
                ResidualLikelihood = resLikelihood,
                ResidualSeverity = resSeverity,
                ReviewDueDate = input.ReviewDueDate,
                Status = input.Status,
                CreatedBy = actor.UserId,
            };
            db.HazardRisks.Add(entity);
            action = "ehs.hazard.created";
            audit.Add(actor.CompanyId, action, nameof(HazardRisk), entity.Id, new
            {
                entity.Code,
                InherentScore = entity.Likelihood * entity.Severity,
                ResidualScore = entity.ResidualLikelihood * entity.ResidualSeverity,
                Status = entity.Status.ToString(),
            });
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        else
        {
            entity = await db.HazardRisks.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct)
                ?? throw new NotFoundException("Hazard risk record not found.");
            actor.RequireBranch(entity.BranchId);

            if (input.BranchId is { } bid && bid != entity.BranchId)
            {
                var newBranch = await ResolveBranchAsync(actor, bid, ct);
                entity.BranchId = newBranch.Id;
            }
            var customCode = Clean(input.Code, 40)?.ToUpperInvariant();
            if (!string.IsNullOrEmpty(customCode) && !string.Equals(customCode, entity.Code, StringComparison.OrdinalIgnoreCase))
            {
                if (await db.HazardRisks.AnyAsync(x => x.CompanyId == actor.CompanyId && x.Code == customCode && x.Id != entity.Id, ct))
                    throw new ConflictException("ehs.hazard_duplicate_code", $"Hazard code '{customCode}' already exists.");
                entity.Code = customCode;
            }

            entity.Area = area;
            entity.Hazard = hazard;
            entity.Likelihood = input.Likelihood;
            entity.Severity = input.Severity;
            entity.Controls = controls;
            entity.ResidualLikelihood = resLikelihood;
            entity.ResidualSeverity = resSeverity;
            entity.ReviewDueDate = input.ReviewDueDate;
            entity.Status = input.Status;

            action = "ehs.hazard.updated";
            audit.Add(actor.CompanyId, action, nameof(HazardRisk), entity.Id, new
            {
                entity.Code,
                InherentScore = entity.Likelihood * entity.Severity,
                ResidualScore = entity.ResidualLikelihood * entity.ResidualSeverity,
                Status = entity.Status.ToString(),
            });
            await db.SaveChangesAsync(ct);
        }

        var branches = await BranchMapAsync(actor.CompanyId, ct);
        return ToHazardView(entity, branches, today);
    }

    // ------------------------------------------------------------------ Safety Inspections

    public async Task<List<SafetyInspectionView>> ListInspectionsAsync(
        Actor actor,
        SafetyInspectionStatus? status,
        Guid? branchId,
        CancellationToken ct = default)
    {
        actor.Require(Permissions.EhsView);
        if (branchId is { } bid) actor.RequireBranch(bid);

        var q = ApplyScope(db.SafetyInspections.AsNoTracking(), actor, branchId);
        if (status is { } st) q = q.Where(x => x.Status == st);

        var list = await q.OrderByDescending(x => x.ScheduledDate).ThenByDescending(x => x.CreatedAt).ToListAsync(ct);
        var branches = await BranchMapAsync(actor.CompanyId, ct);
        return list.Select(i => ToInspectionView(i, branches)).ToList();
    }

    public async Task<SafetyInspectionView> ScheduleInspectionAsync(Actor actor, ScheduleInspectionInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.EhsManage);
        var title = Clean(input.Title, 200) ?? throw new BusinessRuleException("ehs.inspection_title", "Inspection title is required.");
        var area = Clean(input.Area, 140) ?? throw new BusinessRuleException("ehs.inspection_area", "Inspection area is required.");
        var inspector = Clean(input.InspectorName, 120);
        var branch = await ResolveBranchAsync(actor, input.BranchId, ct);
        var checklistJson = SerializeChecklistCompact(input.Checklist);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var number = await NextNumberAsync(actor.CompanyId, "INSP", db.SafetyInspections.Where(x => x.CompanyId == actor.CompanyId).Select(x => x.Number), ct);

        var entity = new SafetyInspection
        {
            CompanyId = actor.CompanyId,
            BranchId = branch.Id,
            Number = number,
            Title = title,
            Area = area,
            ScheduledDate = input.ScheduledDate == default ? DateOnly.FromDateTime(DateTime.UtcNow) : input.ScheduledDate,
            InspectorName = inspector,
            ChecklistJson = checklistJson,
            Status = SafetyInspectionStatus.Scheduled,
            CreatedBy = actor.UserId,
        };
        db.SafetyInspections.Add(entity);
        audit.Add(actor.CompanyId, "ehs.inspection.scheduled", nameof(SafetyInspection), entity.Id, new
        {
            entity.Number,
            entity.Area,
            entity.ScheduledDate,
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        var branches = new Dictionary<Guid, (string Code, string Name)> { [branch.Id] = (branch.Code, branch.Name) };
        return ToInspectionView(entity, branches);
    }

    public async Task<SafetyInspectionView> CompleteInspectionAsync(Actor actor, Guid id, CompleteInspectionInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.EhsManage);
        var entity = await db.SafetyInspections.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Safety inspection not found.");
        actor.RequireBranch(entity.BranchId);

        if (entity.Status == SafetyInspectionStatus.Completed)
            throw new BusinessRuleException("ehs.inspection_completed", "Safety inspection is already completed.");

        var checklist = input.Checklist ?? DeserializeChecklist(entity.ChecklistJson).ToList();
        var passed = input.Passed ?? (checklist.Count == 0 || checklist.All(x => x.Passed));

        entity.ChecklistJson = SerializeChecklistCompact(checklist);
        entity.Findings = Clean(input.Findings, 2000);
        if (!string.IsNullOrWhiteSpace(input.InspectorName))
            entity.InspectorName = Clean(input.InspectorName, 120);
        entity.CompletedDate = input.CompletedDate ?? DateOnly.FromDateTime(DateTime.UtcNow);
        entity.Passed = passed;
        entity.Status = passed ? SafetyInspectionStatus.Completed : SafetyInspectionStatus.ActionRequired;

        audit.Add(actor.CompanyId, "ehs.inspection.completed", nameof(SafetyInspection), entity.Id, new
        {
            entity.Number,
            entity.Passed,
            Status = entity.Status.ToString(),
            ChecklistCount = checklist.Count,
        });
        await db.SaveChangesAsync(ct);

        var branches = await BranchMapAsync(actor.CompanyId, ct);
        return ToInspectionView(entity, branches);
    }

    // ------------------------------------------------------------------ EHS CAPA

    public async Task<List<EhsCapaView>> ListCapasAsync(
        Actor actor,
        EhsCapaStatus? status,
        bool? overdueOnly,
        Guid? branchId,
        CancellationToken ct = default)
    {
        actor.Require(Permissions.EhsView);
        if (branchId is { } bid) actor.RequireBranch(bid);

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var q = ApplyScope(db.EhsCapas.AsNoTracking(), actor, branchId);
        if (status is { } st) q = q.Where(x => x.Status == st);
        if (overdueOnly == true) q = q.Where(x => x.Status != EhsCapaStatus.Closed && x.DueDate < today);

        var list = await q.OrderBy(x => x.Status == EhsCapaStatus.Closed ? 1 : 0).ThenBy(x => x.DueDate).ThenByDescending(x => x.CreatedAt).ToListAsync(ct);
        return await ToCapaViewsAsync(actor.CompanyId, list, today, ct);
    }

    public async Task<EhsCapaView> CreateCapaAsync(Actor actor, CreateCapaInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.EhsManage);
        if (!Enum.IsDefined(input.ActionType)) throw new BusinessRuleException("ehs.capa_type", "Invalid CAPA action type.");
        if (!Enum.IsDefined(input.Priority)) throw new BusinessRuleException("ehs.capa_priority", "Invalid CAPA priority.");

        var title = Clean(input.Title, 200) ?? throw new BusinessRuleException("ehs.capa_title", "CAPA title is required.");
        var description = Clean(input.Description, 2000) ?? throw new BusinessRuleException("ehs.capa_description", "CAPA description is required.");
        var ownerName = Clean(input.OwnerName, 120) ?? throw new BusinessRuleException("ehs.capa_owner", "CAPA owner is required.");

        var branch = await ResolveBranchAsync(actor, input.BranchId, ct);

        SafetyIncident? linkedIncident = null;
        if (input.IncidentId is { } incId)
        {
            linkedIncident = await db.SafetyIncidents.FirstOrDefaultAsync(x => x.Id == incId && x.CompanyId == actor.CompanyId, ct)
                ?? throw new BusinessRuleException("ehs.capa_incident", "Linked safety incident not found.");
            actor.RequireBranch(linkedIncident.BranchId);
        }
        if (input.InspectionId is { } inspId)
        {
            var insp = await db.SafetyInspections.AsNoTracking().FirstOrDefaultAsync(x => x.Id == inspId && x.CompanyId == actor.CompanyId, ct)
                ?? throw new BusinessRuleException("ehs.capa_inspection", "Linked safety inspection not found.");
            actor.RequireBranch(insp.BranchId);
        }
        if (input.HazardId is { } hazId)
        {
            var haz = await db.HazardRisks.AsNoTracking().FirstOrDefaultAsync(x => x.Id == hazId && x.CompanyId == actor.CompanyId, ct)
                ?? throw new BusinessRuleException("ehs.capa_hazard", "Linked hazard risk not found.");
            actor.RequireBranch(haz.BranchId);
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var number = await NextNumberAsync(actor.CompanyId, "CAPA", db.EhsCapas.Where(x => x.CompanyId == actor.CompanyId).Select(x => x.Number), ct);

        var entity = new EhsCapa
        {
            CompanyId = actor.CompanyId,
            BranchId = branch.Id,
            Number = number,
            ActionType = input.ActionType,
            IncidentId = input.IncidentId,
            InspectionId = input.InspectionId,
            HazardId = input.HazardId,
            Title = title,
            Description = description,
            OwnerName = ownerName,
            DueDate = input.DueDate == default ? DateOnly.FromDateTime(DateTime.UtcNow).AddDays(14) : input.DueDate,
            Priority = input.Priority,
            Status = input.StartImmediately ? EhsCapaStatus.InProgress : EhsCapaStatus.Open,
            CreatedBy = actor.UserId,
        };
        db.EhsCapas.Add(entity);

        if (linkedIncident is not null && linkedIncident.Status is IncidentStatus.Reported or IncidentStatus.UnderInvestigation)
        {
            linkedIncident.Status = IncidentStatus.ActionAssigned;
        }

        audit.Add(actor.CompanyId, "ehs.capa.created", nameof(EhsCapa), entity.Id, new
        {
            entity.Number,
            ActionType = entity.ActionType.ToString(),
            Priority = entity.Priority.ToString(),
            entity.DueDate,
            entity.IncidentId,
            entity.InspectionId,
            entity.HazardId,
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        var views = await ToCapaViewsAsync(actor.CompanyId, [entity], DateOnly.FromDateTime(DateTime.UtcNow), ct);
        return views[0];
    }

    public async Task<EhsCapaView> StartCapaAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.EhsManage);
        var entity = await db.EhsCapas.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("EHS CAPA not found.");
        actor.RequireBranch(entity.BranchId);

        if (entity.Status != EhsCapaStatus.Open)
            throw new BusinessRuleException("ehs.capa_status", $"Only open CAPAs can be started (current status: {entity.Status}).");

        entity.Status = EhsCapaStatus.InProgress;
        audit.Add(actor.CompanyId, "ehs.capa.started", nameof(EhsCapa), entity.Id, new { entity.Number });
        await db.SaveChangesAsync(ct);

        var views = await ToCapaViewsAsync(actor.CompanyId, [entity], DateOnly.FromDateTime(DateTime.UtcNow), ct);
        return views[0];
    }

    public async Task<EhsCapaView> CompleteCapaAsync(Actor actor, Guid id, CompleteCapaInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.EhsManage);
        var entity = await db.EhsCapas.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("EHS CAPA not found.");
        actor.RequireBranch(entity.BranchId);

        if (entity.Status is not (EhsCapaStatus.Open or EhsCapaStatus.InProgress))
            throw new BusinessRuleException("ehs.capa_status", $"CAPA cannot be submitted for verification from status {entity.Status}.");

        var notes = Clean(input.CompletionNotes, 1500)
            ?? throw new BusinessRuleException("ehs.capa_completion_notes", "Completion notes are required.");

        entity.CompletionNotes = notes;
        entity.Status = EhsCapaStatus.VerificationPending;
        audit.Add(actor.CompanyId, "ehs.capa.completed", nameof(EhsCapa), entity.Id, new { entity.Number, Status = entity.Status.ToString() });
        await db.SaveChangesAsync(ct);

        var views = await ToCapaViewsAsync(actor.CompanyId, [entity], DateOnly.FromDateTime(DateTime.UtcNow), ct);
        return views[0];
    }

    public async Task<EhsCapaView> VerifyCapaAsync(Actor actor, Guid id, VerifyCapaInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.EhsApprove);
        var entity = await db.EhsCapas.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("EHS CAPA not found.");
        actor.RequireBranch(entity.BranchId);

        if (entity.Status != EhsCapaStatus.VerificationPending)
            throw new BusinessRuleException("ehs.capa_not_pending_verification", "CAPA must be in VerificationPending status before verification.");

        // Maker-checker: creator cannot verify their own CAPA when company approval enforcement is enabled.
        var requireApproval = await db.Companies.AsNoTracking()
            .Where(c => c.Id == actor.CompanyId)
            .Select(c => c.RequireJournalApproval)
            .FirstAsync(ct);

        if (requireApproval && entity.CreatedBy == actor.UserId)
            throw new ForbiddenException("Maker-checker: you cannot verify a CAPA that you created.");

        var notes = Clean(input.VerificationNotes, 1500);
        if (input.Approved)
        {
            entity.Status = EhsCapaStatus.Closed;
            entity.VerificationNotes = notes;
            entity.VerifiedBy = actor.UserId;
            entity.VerifiedAt = DateTimeOffset.UtcNow;
            audit.Add(actor.CompanyId, "ehs.capa.verified", nameof(EhsCapa), entity.Id, new { entity.Number, VerifiedBy = actor.UserId });
        }
        else
        {
            if (string.IsNullOrWhiteSpace(notes))
                throw new BusinessRuleException("ehs.capa_rejection_notes", "Verification notes are required when returning a CAPA for rework.");
            entity.Status = EhsCapaStatus.InProgress;
            entity.VerificationNotes = notes;
            audit.Add(actor.CompanyId, "ehs.capa.reopened", nameof(EhsCapa), entity.Id, new { entity.Number, ReviewedBy = actor.UserId });
        }

        await db.SaveChangesAsync(ct);

        var views = await ToCapaViewsAsync(actor.CompanyId, [entity], DateOnly.FromDateTime(DateTime.UtcNow), ct);
        return views[0];
    }

    // ------------------------------------------------------------------ Environmental Permits

    public async Task<List<EnvironmentalPermitView>> ListPermitsAsync(
        Actor actor,
        EnvironmentalCategory? category,
        PermitStatus? status,
        string? expiryAlert,
        Guid? branchId,
        CancellationToken ct = default)
    {
        actor.Require(Permissions.EhsView);
        if (branchId is { } bid) actor.RequireBranch(bid);

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var soonCutoff = today.AddDays(30);
        var q = ApplyScope(db.EnvironmentalPermits.AsNoTracking(), actor, branchId);
        if (category is { } cat) q = q.Where(x => x.Category == cat);
        if (status is { } st) q = q.Where(x => x.Status == st);

        var list = await q.OrderBy(x => x.ExpiryDate).ThenBy(x => x.PermitNumber).ToListAsync(ct);
        var branches = await BranchMapAsync(actor.CompanyId, ct);
        var views = list.Select(p => ToPermitView(p, branches, today, soonCutoff));
        if (!string.IsNullOrWhiteSpace(expiryAlert))
            views = views.Where(v => string.Equals(v.ExpiryAlert, expiryAlert.Trim(), StringComparison.OrdinalIgnoreCase));
        return views.ToList();
    }

    public async Task<EnvironmentalPermitView> SavePermitAsync(Actor actor, Guid? id, EnvironmentalPermitInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.EhsManage);
        if (!Enum.IsDefined(input.Category)) throw new BusinessRuleException("ehs.permit_category", "Invalid environmental category.");
        if (!Enum.IsDefined(input.Status)) throw new BusinessRuleException("ehs.permit_status", "Invalid permit status.");

        var name = Clean(input.Name, 200) ?? throw new BusinessRuleException("ehs.permit_name", "Permit name is required.");
        var authority = Clean(input.Authority, 160) ?? throw new BusinessRuleException("ehs.permit_authority", "Issuing authority is required.");
        if (input.ExpiryDate < input.IssueDate)
            throw new BusinessRuleException("ehs.permit_dates", "Expiry date must be on or after issue date.");

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var soonCutoff = today.AddDays(30);
        EnvironmentalPermit entity;

        if (id is null)
        {
            var branch = await ResolveBranchAsync(actor, input.BranchId, ct);
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var permitNo = Clean(input.PermitNumber, 60)?.ToUpperInvariant();
            if (string.IsNullOrEmpty(permitNo))
            {
                permitNo = await NextNumberAsync(actor.CompanyId, "ENV", db.EnvironmentalPermits.Where(x => x.CompanyId == actor.CompanyId).Select(x => x.PermitNumber), ct);
            }
            else if (await db.EnvironmentalPermits.AnyAsync(x => x.CompanyId == actor.CompanyId && x.PermitNumber == permitNo, ct))
            {
                throw new ConflictException("ehs.permit_duplicate", $"Permit number '{permitNo}' already exists.");
            }

            entity = new EnvironmentalPermit
            {
                CompanyId = actor.CompanyId,
                BranchId = branch.Id,
                PermitNumber = permitNo,
                Name = name,
                Authority = authority,
                Category = input.Category,
                IssueDate = input.IssueDate,
                ExpiryDate = input.ExpiryDate,
                MeasurementSummary = Clean(input.MeasurementSummary, 1000),
                Status = input.Status,
                Notes = Clean(input.Notes, 1000),
                CreatedBy = actor.UserId,
            };
            db.EnvironmentalPermits.Add(entity);
            audit.Add(actor.CompanyId, "ehs.permit.created", nameof(EnvironmentalPermit), entity.Id, new
            {
                entity.PermitNumber,
                Category = entity.Category.ToString(),
                entity.ExpiryDate,
                Status = entity.Status.ToString(),
            });
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        else
        {
            entity = await db.EnvironmentalPermits.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct)
                ?? throw new NotFoundException("Environmental permit not found.");
            actor.RequireBranch(entity.BranchId);

            if (input.BranchId is { } bid && bid != entity.BranchId)
            {
                var newBranch = await ResolveBranchAsync(actor, bid, ct);
                entity.BranchId = newBranch.Id;
            }
            var customNo = Clean(input.PermitNumber, 60)?.ToUpperInvariant();
            if (!string.IsNullOrEmpty(customNo) && !string.Equals(customNo, entity.PermitNumber, StringComparison.OrdinalIgnoreCase))
            {
                if (await db.EnvironmentalPermits.AnyAsync(x => x.CompanyId == actor.CompanyId && x.PermitNumber == customNo && x.Id != entity.Id, ct))
                    throw new ConflictException("ehs.permit_duplicate", $"Permit number '{customNo}' already exists.");
                entity.PermitNumber = customNo;
            }

            entity.Name = name;
            entity.Authority = authority;
            entity.Category = input.Category;
            entity.IssueDate = input.IssueDate;
            entity.ExpiryDate = input.ExpiryDate;
            entity.MeasurementSummary = Clean(input.MeasurementSummary, 1000);
            entity.Status = input.Status;
            entity.Notes = Clean(input.Notes, 1000);

            audit.Add(actor.CompanyId, "ehs.permit.updated", nameof(EnvironmentalPermit), entity.Id, new
            {
                entity.PermitNumber,
                Category = entity.Category.ToString(),
                entity.ExpiryDate,
                Status = entity.Status.ToString(),
            });
            await db.SaveChangesAsync(ct);
        }

        var branches = await BranchMapAsync(actor.CompanyId, ct);
        return ToPermitView(entity, branches, today, soonCutoff);
    }

    // ------------------------------------------------------------------ Helpers

    private static IQueryable<T> ApplyScope<T>(IQueryable<T> query, Actor actor, Guid? branchId) where T : class, IBranchDocument
    {
        query = query.Where(x => x.CompanyId == actor.CompanyId);
        if (actor.BranchScope is { } scope) query = query.Where(x => scope.Contains(x.BranchId));
        if (branchId is { } bid) query = query.Where(x => x.BranchId == bid);
        return query;
    }

    private async Task<Branch> ResolveBranchAsync(Actor actor, Guid? branchId, CancellationToken ct)
    {
        if (branchId is { } bid)
        {
            actor.RequireBranch(bid);
            return await db.Branches.AsNoTracking().FirstOrDefaultAsync(b => b.Id == bid && b.CompanyId == actor.CompanyId && b.IsActive, ct)
                ?? throw new BusinessRuleException("ehs.branch", "Branch not found or inactive.");
        }

        var q = db.Branches.AsNoTracking().Where(b => b.CompanyId == actor.CompanyId && b.IsActive);
        if (actor.BranchScope is { } scope) q = q.Where(b => scope.Contains(b.Id));
        var branch = await q.OrderByDescending(b => b.IsHeadOffice).ThenBy(b => b.Code).FirstOrDefaultAsync(ct)
            ?? throw new BusinessRuleException("ehs.branch", "No active accessible branch found.");
        actor.RequireBranch(branch.Id);
        return branch;
    }

    private async Task<Dictionary<Guid, (string Code, string Name)>> BranchMapAsync(Guid companyId, CancellationToken ct) =>
        await db.Branches.AsNoTracking()
            .Where(b => b.CompanyId == companyId)
            .ToDictionaryAsync(b => b.Id, b => (b.Code, b.Name), ct);

    private static async Task<string> NextNumberAsync(Guid companyId, string prefix, IQueryable<string> existingQuery, CancellationToken ct)
    {
        _ = companyId;
        var head = prefix + "-";
        var existing = await existingQuery.Where(n => n.StartsWith(head)).ToListAsync(ct);
        var max = 0;
        foreach (var n in existing)
        {
            if (n.Length > head.Length && int.TryParse(n[head.Length..], NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) && parsed > max)
                max = parsed;
        }
        return $"{prefix}-{max + 1:0000}";
    }

    private static SafetyIncidentView ToIncidentView(SafetyIncident x, IReadOnlyDictionary<Guid, (string Code, string Name)> branches, bool canSeeConfidential)
    {
        var (bCode, bName) = branches.TryGetValue(x.BranchId, out var b) ? b : ("", "");
        var redacted = x.IsConfidential && !canSeeConfidential;
        return new SafetyIncidentView(
            x.Id, x.BranchId, bCode, bName, x.Number, x.Kind, x.OccurredAt, x.Location, x.Severity,
            x.InjuryReported, x.PropertyDamage, x.IsConfidential, redacted, x.Title, x.Description,
            redacted ? null : x.ConfidentialInjuryDetails,
            x.RootCause, x.InvestigationNotes, x.Status, x.ClosedBy, x.ClosedAt, x.CreatedAt, x.CreatedBy);
    }

    private static HazardRiskView ToHazardView(HazardRisk h, IReadOnlyDictionary<Guid, (string Code, string Name)> branches, DateOnly today)
    {
        var (bCode, bName) = branches.TryGetValue(h.BranchId, out var b) ? b : ("", "");
        var inherent = h.Likelihood * h.Severity;
        var residual = h.ResidualLikelihood * h.ResidualSeverity;
        var overdue = h.Status != HazardStatus.Closed && h.ReviewDueDate is { } d && d < today;
        return new HazardRiskView(
            h.Id, h.BranchId, bCode, bName, h.Code, h.Area, h.Hazard,
            h.Likelihood, h.Severity, inherent, RiskLevel(inherent),
            h.Controls, h.ResidualLikelihood, h.ResidualSeverity, residual, RiskLevel(residual),
            h.ReviewDueDate, overdue, h.Status, h.CreatedAt);
    }

    private static SafetyInspectionView ToInspectionView(SafetyInspection i, IReadOnlyDictionary<Guid, (string Code, string Name)> branches)
    {
        var (bCode, bName) = branches.TryGetValue(i.BranchId, out var b) ? b : ("", "");
        var items = DeserializeChecklist(i.ChecklistJson);
        return new SafetyInspectionView(
            i.Id, i.BranchId, bCode, bName, i.Number, i.Title, i.Area,
            i.ScheduledDate, i.CompletedDate, i.InspectorName, i.ChecklistJson, items,
            i.Findings, i.Passed, i.Status, i.CreatedAt);
    }

    private async Task<List<EhsCapaView>> ToCapaViewsAsync(Guid companyId, List<EhsCapa> list, DateOnly today, CancellationToken ct)
    {
        if (list.Count == 0) return [];
        var branches = await BranchMapAsync(companyId, ct);

        var incIds = list.Where(c => c.IncidentId.HasValue).Select(c => c.IncidentId!.Value).Distinct().ToList();
        var inspIds = list.Where(c => c.InspectionId.HasValue).Select(c => c.InspectionId!.Value).Distinct().ToList();
        var hazIds = list.Where(c => c.HazardId.HasValue).Select(c => c.HazardId!.Value).Distinct().ToList();

        var incNums = incIds.Count == 0 ? new Dictionary<Guid, string>() : await db.SafetyIncidents.AsNoTracking().Where(x => incIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Number, ct);
        var inspNums = inspIds.Count == 0 ? new Dictionary<Guid, string>() : await db.SafetyInspections.AsNoTracking().Where(x => inspIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Number, ct);
        var hazCodes = hazIds.Count == 0 ? new Dictionary<Guid, string>() : await db.HazardRisks.AsNoTracking().Where(x => hazIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Code, ct);

        return list.Select(c =>
        {
            var (bCode, bName) = branches.TryGetValue(c.BranchId, out var b) ? b : ("", "");
            var overdue = c.Status != EhsCapaStatus.Closed && c.DueDate < today;
            var daysOverdue = overdue ? today.DayNumber - c.DueDate.DayNumber : 0;
            return new EhsCapaView(
                c.Id, c.BranchId, bCode, bName, c.Number, c.ActionType,
                c.IncidentId, c.IncidentId is { } iid && incNums.TryGetValue(iid, out var inum) ? inum : null,
                c.InspectionId, c.InspectionId is { } sid && inspNums.TryGetValue(sid, out var snum) ? snum : null,
                c.HazardId, c.HazardId is { } hid && hazCodes.TryGetValue(hid, out var hcode) ? hcode : null,
                c.Title, c.Description, c.OwnerName, c.DueDate, c.Priority, c.Status,
                overdue, daysOverdue, c.CompletionNotes, c.VerificationNotes, c.VerifiedBy, c.VerifiedAt,
                c.CreatedBy, c.CreatedAt);
        }).ToList();
    }

    private static EnvironmentalPermitView ToPermitView(EnvironmentalPermit p, IReadOnlyDictionary<Guid, (string Code, string Name)> branches, DateOnly today, DateOnly soonCutoff)
    {
        var (bCode, bName) = branches.TryGetValue(p.BranchId, out var b) ? b : ("", "");
        var alert = ClassifyPermitExpiry(p.Status, p.ExpiryDate, today, soonCutoff);
        var daysUntil = p.ExpiryDate.DayNumber - today.DayNumber;
        return new EnvironmentalPermitView(
            p.Id, p.BranchId, bCode, bName, p.PermitNumber, p.Name, p.Authority,
            p.Category, p.IssueDate, p.ExpiryDate, p.MeasurementSummary, p.Status,
            alert, daysUntil, p.Notes, p.CreatedAt);
    }

    private static string ClassifyPermitExpiry(PermitStatus status, DateOnly expiryDate, DateOnly today, DateOnly soonCutoff)
    {
        if (status == PermitStatus.Closed) return "Closed";
        if (status == PermitStatus.Expired || expiryDate < today) return "Expired";
        if (expiryDate <= soonCutoff) return "ExpiringSoon";
        return "Valid";
    }

    private static string RiskLevel(int score) => score switch
    {
        >= 15 => "Critical",
        >= 12 => "High",
        >= 6 => "Medium",
        _ => "Low",
    };

    private static void ValidateRiskDimension(int value, string name)
    {
        if (value is < 1 or > 5)
            throw new BusinessRuleException("ehs.invalid_risk_score", $"{name} must be between 1 and 5.");
    }

    private static string? Clean(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }

    private static string SerializeChecklistCompact(List<InspectionChecklistItem>? items)
    {
        if (items is null || items.Count == 0) return "[]";
        var compact = items
            .Where(x => !string.IsNullOrWhiteSpace(x.Item))
            .Select(x => new CompactChecklistEntry
            {
                I = x.Item.Trim(),
                P = x.Passed,
                N = string.IsNullOrWhiteSpace(x.Notes) ? null : x.Notes.Trim(),
            })
            .ToList();
        if (compact.Count == 0) return "[]";

        var json = JsonSerializer.Serialize(compact, JsonOpts);
        if (json.Length <= ChecklistColumnMaxLength) return json;

        // Drop per-item notes first to stay within column length while preserving all checklist items.
        foreach (var entry in compact) entry.N = null;
        json = JsonSerializer.Serialize(compact, JsonOpts);
        if (json.Length <= ChecklistColumnMaxLength) return json;

        // Proportionally trim labels if many items were supplied.
        var budgetPerItem = Math.Max(8, (ChecklistColumnMaxLength - 2 - compact.Count * 17) / compact.Count);
        foreach (var entry in compact)
        {
            if (entry.I.Length > budgetPerItem) entry.I = entry.I[..budgetPerItem];
        }
        json = JsonSerializer.Serialize(compact, JsonOpts);
        if (json.Length <= ChecklistColumnMaxLength) return json;

        // Final safeguard: keep as many items as fit within 200 chars.
        while (compact.Count > 1 && json.Length > ChecklistColumnMaxLength)
        {
            compact.RemoveAt(compact.Count - 1);
            json = JsonSerializer.Serialize(compact, JsonOpts);
        }
        return json.Length <= ChecklistColumnMaxLength ? json : "[]";
    }

    private static IReadOnlyList<InspectionChecklistItem> DeserializeChecklist(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return [];
            var result = new List<InspectionChecklistItem>();
            foreach (var el in doc.RootElement.EnumerateArray())
            {
                if (el.ValueKind != JsonValueKind.Object) continue;
                var label = TryGetString(el, "i") ?? TryGetString(el, "item") ?? TryGetString(el, "label");
                if (string.IsNullOrWhiteSpace(label)) continue;
                var passed = TryGetBool(el, "p") ?? TryGetBool(el, "passed") ?? TryGetBool(el, "ok") ?? false;
                var notes = TryGetString(el, "n") ?? TryGetString(el, "notes");
                result.Add(new InspectionChecklistItem(label, passed, notes));
            }
            return result;
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static string? TryGetString(JsonElement el, string prop) =>
        el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static bool? TryGetBool(JsonElement el, string prop) =>
        el.TryGetProperty(prop, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : null;
}
