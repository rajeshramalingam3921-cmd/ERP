# VORNLO ERP — Modules 10–18 Audit Report & Implementation Plan

> Date: 2026-12-20  
> Branch: `dev/erp-master-build` (branched from `origin/main` `bf2336f`)  
> Stack: ASP.NET Core 8 + EF Core + PostgreSQL 16 (`backend/`), Next.js 15 / React 19 / TypeScript (`frontend/`)

---

## 1. Existing System Audit (Modules 10–18)

| Module | Existing Backend & DB Evidence | Existing Frontend Pages | Current Status | Key Gaps to Implement |
|---|---|---|---|---|
| **10. HRMS** | `Hr.cs`, `Payroll.cs`, `Settlement.cs`, `Workforce.cs`, `HrControllers.cs`, `HrSettlementControllers.cs` (Employees, Dept/Desig, Attendance, Leave, Holidays, Shifts, Timesheets, Training, Payroll, PF/ESI Returns, Provisions, Final Settlements, Advances, Reimbursements) | `employees`, `attendance`, `payroll`, `statutory-returns`, `provisions`, `final-settlements`, `shifts`, `timesheets`, `training` | **PARTIAL** (Core HR/Payroll strong; 3 sub-areas missing) | 10.2 **Recruitment & Hiring** (Job Requisitions, Candidates, Interviews, Offers, Convert to Employee); 10.8 **Performance Management** (Cycles, Goals/KPIs, Self & Manager Reviews); 10.10 **Employee Self-Service (ESS)** |
| **11. Reports & Analytics** | `ReportsController.cs`, `ManufacturingReportsController.cs`, `TaxReportsController.cs`, `MisService.cs` (25+ financial, procurement, inventory, manufacturing, quality, sales, HR, tax reports + CSV/PDF export + Executive Dashboard) | `dashboard`, 25+ `reports/*` pages | **PARTIAL** (Standard reports complete; custom builder missing) | 11.9 **Custom Report Builder & Saved Reports** (Multi-source authorized query builder, column selection, filters, grouping/aggregates, save/share, CSV/PDF export) |
| **12. Administration** | `AdminController.cs`, `CompaniesController.cs`, `SecurityController.cs`, `SystemController.cs`, `SodAuditController.cs`, `ApprovalsController.cs`, `NotificationsController.cs`, `ApprovalInboxService.cs` | `settings`, `workflows`, `import`, `tally-xml`, `users`, `sod-audit`, `audit`, `module-switches`, `system-health`, `notifications` | **PARTIAL** (Backend strong; web approval inbox & module-switch gaps) | **Unified Web Approval Inbox** (`/approvals` + expanded queues in `ApprovalInboxService`); **MOD-1** module switch enforcement for nested reports & standard costs; **SEC-4** avoid unauthenticated `/auth/refresh` on public pages |
| **13. CRM** | `Crm.cs`, `ServiceContracts.cs`, `Phase12Controllers.cs` (`Lead`, `LeadActivity`, `ServiceTicket`, `ServiceContract`) | `crm`, `service-tickets`, `service-contracts` | **PARTIAL** (Leads & Service exist; Pipeline/Campaigns/360 missing) | 13.3 **Sales Pipeline Board & Forecast Analytics**; 13.5 **Campaigns & ROI**; 13.6 **Customer 360** unified view across CRM, Sales, AR, Service & DMS |
| **14. Project Management** | `Phase12.cs`, `Wbs.cs`, `Phase12Controllers.cs`, `EnterpriseP5Controllers.cs` (`Project`, `ProjectMilestone`, `WbsElement`, costing tags on journals/POs/timesheets) | `projects`, `timesheets` | **PARTIAL** (Projects/WBS/Milestones exist; Tasks/Risks/Detail workspace missing) | 14.2/14.3/14.6 **Project Tasks & Resource Hours**, **Risk & Issue Register**, **Project Detail & Profitability Workspace** (`/projects/[id]`) |
| **15. PLM** | `Engineering.cs`, `EnterpriseP5Controllers.cs` (`EngineeringChange`, `BomRevision`) | `engineering-changes`, `boms` | **PARTIAL** (ECR/ECO & BOM revisions exist; Drawing/Spec control missing) | 15.1/15.4 **Engineering Drawings & CAD Specifications** (integrated with DMS version control, approval workflow, Item/BOM/ECO linkage) |
| **16. EHS** | None | None | **MISSING** | Full switchable `EHS` module: **Safety Incidents & Near-Misses** (confidential injury guard), **Hazard & Risk Matrix**, **Safety Inspections**, **EHS CAPA**, **Environmental Permits & Compliance**, **EHS Dashboard & Reports** |
| **17. Logistics & Transport** | `Transport.cs`, `EnterpriseP5Controllers.cs` (`Carrier`, `Shipment`, `ShipmentDelivery`, POD capture, carrier performance report) | `shipments`, `carriers`, `transport-report` | **PARTIAL** (Carriers & Shipments exist; Vehicles & Trip Sheets missing) | 17.2 **Vehicle Master & Compliance Expiry Alerts** (permit/insurance/fitness); 17.7 **Route & Trip Sheets** (odometer, fuel/trip expenses, stops, linked shipments) |
| **18. Document Management** | `Attachment.cs`, `AttachmentService.cs`, `IFileStorage` (basic per-record attachments only) | Embedded `Attachments` panel only | **PARTIAL** (Raw attachments only; no controlled DMS) | Full **Document Management System** (`ControlledDocument`, `DocumentVersion`, `DocumentAuditEvent`): Categories, Tags, Version Control, Check-Out/Check-In, Maker-Checker Approval, Role/Confidentiality Access Control, Expiry Alerts, Secure Download via `IFileStorage`, Immutable Audit Trail |

---

## 2. Architecture & Safety Principles

1. **Zero rewrite / zero destructive changes:** All existing entities, routes, UI components, and tests are preserved untouched.
2. **Additive single migration (`M10_18_EnterpriseModules`):** All new tables and nullable columns (`Employee.UserId`, `Lead.CampaignId`, `Lead.ProbabilityPercent`) are purely additive with proper foreign keys, `CompanyId` tenant scoping, and indexes.
3. **Server-side authorization everywhere:** Every new endpoint uses `[Authorize, CompanyAccess]`, explicit `Actor.Require(...)` permission checks, branch scoping where applicable, and must pass `PermissionSweepTests`.
4. **Module switches respected:** `EHS` added as a configurable optional module switch (`EHS` → `["ehs"]`); `MOD-1` fixed so `PP` and `QM` switches enforce nested report & standard-cost routes.
5. **No fake integrations or simulated data:** GPS/IoT/biometric/external AI remain explicitly undocumented/disabled unless configured; every dashboard, report, and workflow operates strictly on persisted PostgreSQL data.

---

## 3. Staged Implementation Plan

1. **Stage 1 (Foundation & Module 12):** Complete MOD-1 tests, SEC-4 public login fix, and Unified Web Approval Inbox (`/approvals`).
2. **Stage 2 (Schema & Additive Migration):** Add domain models for Modules 10, 11, 13, 14, 15/18, 16, 17, register in `RajexDbContext`, add `ehs.*` & `documents.*` permissions, and generate verified additive migration `M10_18_EnterpriseModules`.
3. **Stage 3 (Backend Services, Controllers & Integration Tests):** Implement services, controllers, and `[PgFact]` integration tests covering permissions, workflows, cross-company isolation, maker-checker rules, and calculations across Modules 10–18.
4. **Stage 4 (Frontend UI & Navigation):** Build responsive VORNLO UI pages for all new modules/submenus using existing design system components (`PageHeader`, `Alert`, `Badge`, `Tabs`, `Modal`, `Empty`, `Loading`), register in `modules.ts`.
5. **Stage 5 (Full Verification, Docs & Delivery):** Run `dotnet build -warnaserror`, full `dotnet test` (including `PermissionSweepTests`), `tsc --noEmit`, `npm run lint`, `npm run build`, update status/release docs, commit, push, merge, and verify CI + deployment.
