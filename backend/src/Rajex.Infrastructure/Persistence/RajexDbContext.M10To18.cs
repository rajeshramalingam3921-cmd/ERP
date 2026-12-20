using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Crm;
using Rajex.Domain.Documents;
using Rajex.Domain.Ehs;
using Rajex.Domain.Enterprise;
using Rajex.Domain.Hr;
using Rajex.Domain.Identity;
using Rajex.Domain.Logistics;
using Rajex.Domain.Organization;
using Rajex.Domain.Reporting;

namespace Rajex.Infrastructure.Persistence;

/// <summary>Modules 10–18 enterprise additions: HR Recruitment &amp; Performance, Report Builder, CRM Campaigns, Project Tasks/Risks, EHS, Logistics Fleet/Trips, and Controlled DMS.</summary>
public partial class RajexDbContext
{
    // Module 10 — HRMS Recruitment & Performance
    public DbSet<JobRequisition> JobRequisitions => Set<JobRequisition>();
    public DbSet<CandidateApplication> CandidateApplications => Set<CandidateApplication>();
    public DbSet<PerformanceCycle> PerformanceCycles => Set<PerformanceCycle>();
    public DbSet<PerformanceReview> PerformanceReviews => Set<PerformanceReview>();
    public DbSet<PerformanceGoal> PerformanceGoals => Set<PerformanceGoal>();

    // Module 11 — Report Builder
    public DbSet<SavedReport> SavedReports => Set<SavedReport>();

    // Module 13 — CRM Campaigns
    public DbSet<CrmCampaign> CrmCampaigns => Set<CrmCampaign>();

    // Module 14 — Project Tasks & Risk/Issue Register
    public DbSet<ProjectTask> ProjectTasks => Set<ProjectTask>();
    public DbSet<ProjectRiskIssue> ProjectRiskIssues => Set<ProjectRiskIssue>();

    // Module 16 — EHS
    public DbSet<SafetyIncident> SafetyIncidents => Set<SafetyIncident>();
    public DbSet<HazardRisk> HazardRisks => Set<HazardRisk>();
    public DbSet<SafetyInspection> SafetyInspections => Set<SafetyInspection>();
    public DbSet<EhsCapa> EhsCapas => Set<EhsCapa>();
    public DbSet<EnvironmentalPermit> EnvironmentalPermits => Set<EnvironmentalPermit>();

    // Module 17 — Logistics Vehicles & Trip Sheets
    public DbSet<Vehicle> Vehicles => Set<Vehicle>();
    public DbSet<TripSheet> TripSheets => Set<TripSheet>();
    public DbSet<TripShipment> TripShipments => Set<TripShipment>();

    // Module 18 & 15.4 — Controlled Document Management
    public DbSet<ControlledDocument> ControlledDocuments => Set<ControlledDocument>();
    public DbSet<DocumentVersion> DocumentVersions => Set<DocumentVersion>();
    public DbSet<DocumentAuditEvent> DocumentAuditEvents => Set<DocumentAuditEvent>();

    private static void ConfigureM10To18(ModelBuilder m)
    {
        // Employee optional User link for ESS
        m.Entity<Employee>(e =>
        {
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.SetNull);
            e.HasIndex(x => new { x.CompanyId, x.UserId });
        });

        // Module 10.2 — Recruitment
        m.Entity<JobRequisition>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Department>().WithMany().HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<Designation>().WithMany().HasForeignKey(x => x.DesignationId).OnDelete(DeleteBehavior.SetNull);
            e.Property(x => x.Code).HasMaxLength(40);
            e.Property(x => x.Title).HasMaxLength(160);
            e.Property(x => x.EmploymentType).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.BudgetCtcMin).HasPrecision(18, 2);
            e.Property(x => x.BudgetCtcMax).HasPrecision(18, 2);
            e.Property(x => x.Justification).HasMaxLength(1000);
            e.Property(x => x.JobDescription).HasMaxLength(4000);
            e.Property(x => x.RejectionReason).HasMaxLength(500);
            e.HasMany(x => x.Candidates).WithOne().HasForeignKey(c => c.RequisitionId).OnDelete(DeleteBehavior.Cascade);
            e.ToTable(t => t.HasCheckConstraint("ck_job_req_openings", "openings > 0"));
        });
        m.Entity<CandidateApplication>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.RequisitionId });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Employee>().WithMany().HasForeignKey(x => x.ConvertedEmployeeId).OnDelete(DeleteBehavior.SetNull);
            e.Property(x => x.CandidateName).HasMaxLength(140);
            e.Property(x => x.Email).HasMaxLength(200);
            e.Property(x => x.Phone).HasMaxLength(30);
            e.Property(x => x.Source).HasMaxLength(60);
            e.Property(x => x.ExperienceYears).HasPrecision(5, 1);
            e.Property(x => x.ExpectedCtc).HasPrecision(18, 2);
            e.Property(x => x.OfferedCtc).HasPrecision(18, 2);
            e.Property(x => x.Stage).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.InterviewerName).HasMaxLength(120);
            e.Property(x => x.InterviewFeedback).HasMaxLength(2000);
            e.Property(x => x.Notes).HasMaxLength(1000);
        });

        // Module 10.8 — Performance
        m.Entity<PerformanceCycle>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Code).HasMaxLength(40);
            e.Property(x => x.Name).HasMaxLength(140);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Notes).HasMaxLength(1000);
        });
        m.Entity<PerformanceReview>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.CycleId, x.EmployeeId }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<PerformanceCycle>().WithMany().HasForeignKey(x => x.CycleId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Employee>().WithMany().HasForeignKey(x => x.ReviewerEmployeeId).OnDelete(DeleteBehavior.SetNull);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.SelfRating).HasPrecision(4, 2);
            e.Property(x => x.ManagerRating).HasPrecision(4, 2);
            e.Property(x => x.FinalRating).HasPrecision(4, 2);
            e.Property(x => x.SelfComments).HasMaxLength(2000);
            e.Property(x => x.ManagerComments).HasMaxLength(2000);
            e.Property(x => x.DevelopmentPlan).HasMaxLength(2000);
            e.HasMany(x => x.Goals).WithOne().HasForeignKey(g => g.ReviewId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<PerformanceGoal>(e =>
        {
            e.HasIndex(x => x.ReviewId);
            e.Property(x => x.Title).HasMaxLength(200);
            e.Property(x => x.Metric).HasMaxLength(200);
            e.Property(x => x.WeightPercent).HasPrecision(5, 2);
            e.Property(x => x.SelfScore).HasPrecision(4, 2);
            e.Property(x => x.ManagerScore).HasPrecision(4, 2);
            e.Property(x => x.Comments).HasMaxLength(500);
        });

        // Module 11.9 — Saved Reports
        m.Entity<SavedReport>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Name }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Name).HasMaxLength(140);
            e.Property(x => x.Description).HasMaxLength(500);
            e.Property(x => x.DataSource).HasMaxLength(60);
            e.Property(x => x.GroupBy).HasMaxLength(60);
            e.Property(x => x.SortBy).HasMaxLength(60);
        });

        // Module 13.5 — CRM Campaigns
        m.Entity<CrmCampaign>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Code).HasMaxLength(40);
            e.Property(x => x.Name).HasMaxLength(160);
            e.Property(x => x.Channel).HasMaxLength(60);
            e.Property(x => x.AudienceSegment).HasMaxLength(200);
            e.Property(x => x.Budget).HasPrecision(18, 2);
            e.Property(x => x.ActualSpend).HasPrecision(18, 2);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Notes).HasMaxLength(1000);
        });
        m.Entity<Lead>(e =>
        {
            e.HasOne<CrmCampaign>().WithMany().HasForeignKey(x => x.CampaignId).OnDelete(DeleteBehavior.SetNull);
            e.HasIndex(x => new { x.CompanyId, x.CampaignId });
        });

        // Module 14 — Project Tasks & Risks
        m.Entity<ProjectTask>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.ProjectId, x.Code }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Project>().WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<WbsElement>().WithMany().HasForeignKey(x => x.WbsElementId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<Employee>().WithMany().HasForeignKey(x => x.AssigneeEmployeeId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<ProjectTask>().WithMany().HasForeignKey(x => x.DependsOnTaskId).OnDelete(DeleteBehavior.SetNull);
            e.Property(x => x.Code).HasMaxLength(40);
            e.Property(x => x.Title).HasMaxLength(200);
            e.Property(x => x.Description).HasMaxLength(1000);
            e.Property(x => x.PlannedHours).HasPrecision(10, 2);
            e.Property(x => x.ActualHours).HasPrecision(10, 2);
            e.Property(x => x.Priority).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.ToTable(t => t.HasCheckConstraint("ck_project_tasks_pct", "percent_complete >= 0 AND percent_complete <= 100"));
        });
        m.Entity<ProjectRiskIssue>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.ProjectId });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Project>().WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Employee>().WithMany().HasForeignKey(x => x.OwnerEmployeeId).OnDelete(DeleteBehavior.SetNull);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Title).HasMaxLength(200);
            e.Property(x => x.Description).HasMaxLength(1000);
            e.Property(x => x.Severity).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.MitigationPlan).HasMaxLength(1000);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.ToTable(t => t.HasCheckConstraint("ck_project_risk_likelihood", "likelihood >= 1 AND likelihood <= 5"));
        });

        // Module 16 — EHS
        m.Entity<SafetyIncident>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.Status, x.OccurredAt });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Number).HasMaxLength(40);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.Location).HasMaxLength(160);
            e.Property(x => x.Severity).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Title).HasMaxLength(200);
            e.Property(x => x.Description).HasMaxLength(2000);
            e.Property(x => x.ConfidentialInjuryDetails).HasMaxLength(2000);
            e.Property(x => x.RootCause).HasMaxLength(1500);
            e.Property(x => x.InvestigationNotes).HasMaxLength(2000);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(30);
        });
        m.Entity<HazardRisk>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Code).HasMaxLength(40);
            e.Property(x => x.Area).HasMaxLength(140);
            e.Property(x => x.Hazard).HasMaxLength(300);
            e.Property(x => x.Controls).HasMaxLength(1500);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.ToTable(t => t.HasCheckConstraint("ck_hazard_risk_scores", "likelihood BETWEEN 1 AND 5 AND severity BETWEEN 1 AND 5 AND residual_likelihood BETWEEN 1 AND 5 AND residual_severity BETWEEN 1 AND 5"));
        });
        m.Entity<SafetyInspection>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Number).HasMaxLength(40);
            e.Property(x => x.Title).HasMaxLength(200);
            e.Property(x => x.Area).HasMaxLength(140);
            e.Property(x => x.InspectorName).HasMaxLength(120);
            e.Property(x => x.Findings).HasMaxLength(2000);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        });
        m.Entity<EhsCapa>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.Status, x.DueDate });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<SafetyIncident>().WithMany().HasForeignKey(x => x.IncidentId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<SafetyInspection>().WithMany().HasForeignKey(x => x.InspectionId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<HazardRisk>().WithMany().HasForeignKey(x => x.HazardId).OnDelete(DeleteBehavior.SetNull);
            e.Property(x => x.Number).HasMaxLength(40);
            e.Property(x => x.ActionType).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Title).HasMaxLength(200);
            e.Property(x => x.Description).HasMaxLength(2000);
            e.Property(x => x.OwnerName).HasMaxLength(120);
            e.Property(x => x.Priority).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.CompletionNotes).HasMaxLength(1500);
            e.Property(x => x.VerificationNotes).HasMaxLength(1500);
        });
        m.Entity<EnvironmentalPermit>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.PermitNumber }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.PermitNumber).HasMaxLength(60);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Authority).HasMaxLength(160);
            e.Property(x => x.Category).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.MeasurementSummary).HasMaxLength(1000);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Notes).HasMaxLength(1000);
        });

        // Module 17 — Vehicles & Trip Sheets
        m.Entity<Vehicle>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.RegistrationNo }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Carrier>().WithMany().HasForeignKey(x => x.CarrierId).OnDelete(DeleteBehavior.SetNull);
            e.Property(x => x.RegistrationNo).HasMaxLength(40);
            e.Property(x => x.VehicleType).HasMaxLength(60);
            e.Property(x => x.CapacityKg).HasPrecision(14, 2);
            e.Property(x => x.DriverName).HasMaxLength(120);
            e.Property(x => x.DriverPhone).HasMaxLength(30);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Notes).HasMaxLength(1000);
        });
        m.Entity<TripSheet>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Vehicle>().WithMany().HasForeignKey(x => x.VehicleId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<Carrier>().WithMany().HasForeignKey(x => x.CarrierId).OnDelete(DeleteBehavior.SetNull);
            e.Property(x => x.Number).HasMaxLength(40);
            e.Property(x => x.DriverName).HasMaxLength(120);
            e.Property(x => x.DriverPhone).HasMaxLength(30);
            e.Property(x => x.Origin).HasMaxLength(160);
            e.Property(x => x.Destination).HasMaxLength(160);
            e.Property(x => x.RouteStops).HasMaxLength(1000);
            e.Property(x => x.OdometerStart).HasPrecision(12, 1);
            e.Property(x => x.OdometerEnd).HasPrecision(12, 1);
            e.Property(x => x.FuelCost).HasPrecision(18, 2);
            e.Property(x => x.TollAndOtherCost).HasPrecision(18, 2);
            e.Property(x => x.DelayNotes).HasMaxLength(1000);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.HasMany(x => x.Shipments).WithOne().HasForeignKey(s => s.TripSheetId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<TripShipment>(e =>
        {
            e.HasIndex(x => new { x.TripSheetId, x.ShipmentId }).IsUnique();
            e.HasOne<Shipment>().WithMany().HasForeignKey(x => x.ShipmentId).OnDelete(DeleteBehavior.Restrict);
        });

        // Module 18 & 15.4 — Controlled Document Management
        m.Entity<ControlledDocument>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.DocNumber }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.Category, x.Status });
            e.HasIndex(x => new { x.CompanyId, x.ExpiryDate });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.DocNumber).HasMaxLength(50);
            e.Property(x => x.Title).HasMaxLength(200);
            e.Property(x => x.Category).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.Tags).HasMaxLength(400);
            e.Property(x => x.Description).HasMaxLength(2000);
            e.Property(x => x.LinkedEntityType).HasMaxLength(60);
            e.Property(x => x.AccessScope).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.RequiredPermission).HasMaxLength(200);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.RejectionNotes).HasMaxLength(1000);
            e.HasMany(x => x.Versions).WithOne().HasForeignKey(v => v.DocumentId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.AuditEvents).WithOne().HasForeignKey(a => a.DocumentId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<DocumentVersion>(e =>
        {
            e.HasIndex(x => new { x.DocumentId, x.VersionNo }).IsUnique();
            e.Property(x => x.FileName).HasMaxLength(255);
            e.Property(x => x.ContentType).HasMaxLength(120);
            e.Property(x => x.Sha256).HasMaxLength(64);
            e.Property(x => x.StorageKey).HasMaxLength(500);
            e.Property(x => x.RevisionNotes).HasMaxLength(1000);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        });
        m.Entity<DocumentAuditEvent>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.DocumentId, x.OccurredAt });
            e.Property(x => x.Action).HasMaxLength(50);
            e.Property(x => x.Detail).HasMaxLength(1000);
        });
    }
}
