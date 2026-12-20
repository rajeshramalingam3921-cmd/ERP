# VORNLO ERP — Role, Permission & Security Matrix

**Baseline:** Branch `dev/erp-master-build`, commit `bf2336f` (post PR #14/#15/#16)  
**Source of Truth:**
- `backend/src/Rajex.Domain/Identity/Permissions.cs` (65 permission codes, 17 template roles)
- `backend/src/Rajex.Domain/Identity/User.cs`, `Security.cs`
- `backend/src/Rajex.Domain/Organization/ModuleSwitches.cs`, `Company.cs`
- `backend/src/Rajex.Api/Infrastructure/CompanyAccessAttribute.cs`, `Middleware.cs`, `Program.cs`
- `backend/src/Rajex.Api/Auth/AuthService.cs`, `TwoFactorService.cs`
- `backend/src/Rajex.Infrastructure/Services/PermissionService.cs`, `Actor.cs`, `UserAdminService.cs`
- `backend/src/Rajex.Infrastructure/Services/Hr/EmployeeService.cs`, `PayrollService.cs`, `PayrollDistributionService.cs`, `StatutoryReturnService.cs`
- `backend/src/Rajex.Infrastructure/Services/Purchasing/SupplierBankService.cs`
- `backend/tests/Rajex.Tests/Integration/PermissionSweepTests.cs`, `AccessControlTests.cs`, `SecurityTests.cs`, `AuthTests.cs`

---

## 1. Server-Side Security & Authorization Architecture

Authorization in VORNLO is enforced strictly on the ASP.NET Core server. UI menu hiding (`frontend/src/lib/modules.ts` `perm` gates) is strictly a usability aid and is never relied upon for security.

```mermaid
flowchart TD
    Req["HTTP Request to /api/v1/companies/{companyId}/..."] --> Fwd["ForwardedHeadersMiddleware\n(Honours X-Forwarded-For/Proto only from KnownNetworks/KnownProxies)"]
    Fwd --> Corr["CorrelationIdMiddleware & RequestLoggingMiddleware\n(Route templates logged; IDs/queries/bodies redacted)"]
    Corr --> SecHdr["SecurityHeadersMiddleware\n(nosniff, DENY, no-referrer, COOP, CSP default-src 'none', Cache-Control: no-store)"]
    SecHdr --> Err["ErrorHandlingMiddleware\n(RFC 7807 ProblemDetails; never leaks internals)"]
    Err --> AuthN["JwtBearer Authentication\n(HS256, ClockSkew 30s) + OnTokenValidated:\nSessionService.IsActiveAsync(sid)"]
    AuthN -->|Invalid / Revoked| R401["401 Unauthorized"]
    AuthN --> RL["RateLimiter\n(auth: 20/min, refresh: 120/min, password-reset: 10/hr, global: 600/min)"]
    RL -->|Exceeded| R429["429 Too Many Requests"]
    RL --> CA["[CompanyAccess] Action Filter (Order = -3000)\nRuns BEFORE model validation (Order = -2000)"]
    CA --> Resolve["PermissionService.ResolveAsync(userId, companyId)\nRequires active User + active Company + ≥1 UserCompanyRole"]
    Resolve -->|Null / Outsider| R404["404 Company not found\n(Prevents tenant ID probing)"]
    Resolve --> ModChk["ModuleSwitches.ForSegment(pathSegment[4])\nChecks Company.DisabledModules"]
    ModChk -->|Module Off| R403Mod["403 Forbidden (code: module.disabled)\nApplies to ALL users incl. Administrator"]
    ModChk --> Svc["Controller / Domain Service\nactor.Require(Permissions.X) + actor.RequireBranch(branchId)\n+ Maker-Checker + Role.ApprovalLimit"]
    Svc -->|Missing Perm / Branch / Maker-Checker / Limit| R403["403 Forbidden / 422 BusinessRuleException"]
    Svc -->|Authorized| DB["PostgreSQL 16 + 124 Trigger Guards\n+ Atomic AuditWriter (append-only audit_logs)"]
```

### 1.1 Layer 1 — Authentication, Sessions, Password Policy & 2FA

| Control | Implementation Details | Code Evidence |
|---|---|---|
| **Password Hashing** | PBKDF2 with HMAC-SHA512, 100,000 iterations, per-password random salt via ASP.NET Core Identity `PasswordHasher<User>`; automatic rehash on login when upgraded. | `backend/src/Rajex.Infrastructure/Security/PasswordService.cs:7-20` |
| **Password Complexity** | Length 10–128 characters; must contain at least 3 of 4 character classes (lowercase, uppercase, digit, symbol). | `PasswordService.cs:22-31` |
| **Login Enumeration & Timing** | Unknown email performs dummy PBKDF2 verify (`DummyHash`) and returns identical error (`422 auth.invalid_credentials`: `"Invalid email or password."`). Forgot-password always returns `202` regardless of account existence. | `AuthService.cs:75,104-108,362`; `docs/phase9/security.md:9` |
| **Account Lockout** | 5 consecutive failed logins (`Jwt:MaxFailedLogins`) or 10 consecutive failed 2FA codes (`TwoFactor:MaxFailedCodes`) lock the account for 15 minutes (`Jwt:LockoutMinutes`), returning `403 Forbidden` and auditing `auth.locked_out`. | `AuthService.cs:24-25,110-126`; `TwoFactorService.cs:24-25,132-140` |
| **Access Token (JWT)** | HS256 signed with `Jwt__SigningKey` (mandatory ≥32 bytes outside Development/Testing; startup fails otherwise). Lifetime 15 min (`AccessTokenMinutes`), `ClockSkew = 30s`, `MapInboundClaims = false`. Claims: `sub`, `email`, `name`, `jti`, `sid`. | `Program.cs:24-31,95-103`; `AuthService.cs:342-347` |
| **Immediate Session Revocation** | `JwtBearerEvents.OnTokenValidated` verifies the `sid` claim via `SessionService.IsActiveAsync` on every request (short cache TTL), stopping revoked devices/sessions within seconds instead of waiting for JWT expiry. | `Program.cs:104-115` |
| **Refresh Token Rotation & Theft Detection** | 384-bit CSPRNG token stored only as SHA-256 hash (`RefreshToken.TokenHash`), delivered to browsers via `HttpOnly`, `Secure` (outside HTTP dev), `SameSite=Strict`, `Path=/api/v1/auth` cookie `rajex_rt`. Atomic conditional rotation (`ExecuteUpdateAsync` inside transaction); replay beyond the 30s concurrency grace window revokes the entire `UserSession` family and audits `auth.refresh_reuse_detected`. Absolute caps: 30d web (`WebSessionDays`), 90d mobile (`MobileSessionDays`), max 20 concurrent sessions/user (LRU eviction). | `AuthService.cs:26-38,228-293,349-361`; `AuthController.cs:151-156` |
| **Two-Factor Auth (TOTP)** | RFC 6238 (HMAC-SHA1, 30s step, 6 digits, ±1 step window, 160-bit secret). Secrets encrypted at rest via ASP.NET Core Data Protection (`Rajex.TwoFactor.Secret.v1`, persisted in `DataProtection__KeysPath`; refuses setup with `503 two_factor.unavailable` if unpersisted outside Dev/Test). Replay blocked via conditional `LastUsedStep < step` update. 10 single-use SHA-256 hashed recovery codes. Company policy (`CompanySecurityPolicy.RequireTwoFactor`) enforces mandatory 2FA, requires admin's own 2FA first, revokes non-2FA members' sessions immediately, and forces enrolment on next browser sign-in. | `TwoFactorService.cs:16-360`; `Program.cs:74-90` |
| **Rate Limiting** | Fixed-window limiters returning `429`: `auth` = 20/min per client IP; `refresh` = 120/min per client IP; `password-reset` = 10/hr per client IP (+ 3/hr per account in DB); `GlobalLimiter` = 600/min per authenticated `userId` (or client IP if anonymous). `/health/*` and `/metrics` bypass rate limiting. | `Program.cs:119-133`; `Monitoring.cs:208-216` |
| **Security Headers** | API (`Middleware.cs:25-39`): `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`, `Referrer-Policy: no-referrer`, `Cross-Origin-Opener-Policy: same-origin`, `Content-Security-Policy: default-src 'none'; frame-ancestors 'none'` (except `/swagger`), `Cache-Control: no-store` on `/api/*`, plus `UseHsts()` in non-Dev/Test. Web (`frontend/next.config.ts:7-16`): `poweredByHeader: false`, `nosniff`, `DENY`, `Referrer-Policy: same-origin`, `Permissions-Policy: camera=(), microphone=(), geolocation=()`. | `Middleware.cs:25-39`; `Program.cs:190`; `frontend/next.config.ts:7-16` |

### 1.2 Layer 2 — Multi-Tenant Isolation & Optional Module Switches (`CompanyAccessAttribute`)

1. **Filter Execution Order (`Order = -3000`):** `CompanyAccessAttribute` implements `IAsyncActionFilter, IOrderedFilter` with `Order => -3000`, intentionally executing *before* ASP.NET Core's automatic `ModelStateInvalidFilter` (`Order = -2000`). A cross-tenant caller sending an invalid JSON payload receives `404 Company not found` rather than `400 Validation failed`, preventing tenant existence oracle leaks (verified by `PermissionSweepTests`).
2. **Tenant Isolation (`404`):** `PermissionService.ResolveAsync(userId, companyId)` queries `UserCompanyRoles` joined with `Users` (`u.IsActive == true`) and `Companies` (`c.IsActive == true`). If zero active grants exist, the filter short-circuits with HTTP `404` (`ProblemDetails { Status = 404, Title = "Company not found." }`).
   - **Important Principle:** `User.IsSystemAdmin` (`User.cs:13`) allows creating new companies (`POST /api/v1/companies`) and viewing shared-server details on `/system/health`, but **does not grant automatic access to any company's business data** without an explicit `UserCompanyRole` assignment.
3. **Optional Module Kill-Switch (`403 module.disabled`):** After resolving the `Actor`, `CompanyAccessAttribute` extracts URL segment index 4 (`/api/v1/companies/{companyId}/{segment}/...`) and looks it up in `ModuleSwitches.ForSegment(segment)`. If the module code is present in `Company.DisabledModules`, the request is rejected with HTTP `403` and RFC 7807 extension `"code": "module.disabled"` **for every user, including company Administrators**.

| Optional Module Code | Display Name | Guarded API Route Segments | Can Be Disabled? |
|---|---|---|---|
| `PP` | Production (BOMs, MRP, shop floor) | `manufacturing`, `job-work` | Yes (`company.manage`) |
| `QM` | Quality | `quality` | Yes (`company.manage`) |
| `PM` | Plant maintenance | `maintenance` | Yes (`company.manage`) |
| `PLM` | Engineering changes | `engineering-changes` | Yes (`company.manage`) |
| `SCM` | Supply chain planning | `supply-chain` | Yes (`company.manage`) |
| `PS` | Projects | `projects` | Yes (`company.manage`) |
| `TM` | Transport | `transport` | Yes (`company.manage`) |
| `CRM` | CRM and service | `crm`, `service-contracts` | Yes (`company.manage`) |
| *(Core modules)* | FI/CO, TAX, MM, SD, IM, WM, HR, RPT, ADM | All other segments | **No** (`modules.unknown`) |

### 1.3 Layer 3 — Permission & Branch-Scope Enforcement Model

> **Architectural Clarification (Imperative vs Attribute Enforcement):**  
> VORNLO does **not** use a declarative `[RequirePermission]` MVC filter attribute on controllers. Instead, every company-scoped controller carries `[Authorize, CompanyAccess]`, which attaches the resolved `Actor` record (`UserId`, `CompanyId`, `Permissions`, `BranchScope`, `ApprovalLimit`, `HasUnlimitedApproval`) to `HttpContext.Items["rajex.actor"]`. Every service method (and select thin controller endpoints in `CompaniesController`, `AccountsController`, `AdminController`, `SystemController`) imperatively invokes:
> - `actor.Require(Permissions.<Code>)` → throws `ForbiddenException` (`HTTP 403`)
> - `actor.RequireBranch(branchId)` / `actor.CanAccessBranch(branchId)` → throws `ForbiddenException` (`403`) on writes or `NotFoundException` (`404`) on single-document reads outside the actor's assigned branches (`BranchScope == null` grants all-branch access).
> - `actor.Has(Permissions.<Code>)` → conditionally gates sensitive PII/bank fields or multi-topic assistant/MIS sections.
>
> **Why this design works well:** Because checks live in the domain services, every entry point — REST controllers, `ApprovalInboxService` (mobile approvals), `BulkImportService`, and `AssistantService` — inherits identical permission, branch-scope, and maker-checker enforcement automatically.
>
> **Automated Guardrail against Missing Checks:** `PermissionSweepTests` (`backend/tests/Rajex.Tests/Integration/PermissionSweepTests.cs`) dynamically enumerates every route matching `/api/v1/companies/{companyId...}` directly from ASP.NET Core's `EndpointDataSource` (>300 endpoints, >150 write endpoints — 378+ at Phase 7) and asserts:
> 1. Anonymous callers receive `401 Unauthorized` (or `415` on multipart `/attachments` before auth runs).
> 2. An `Administrator` of a *different* company receives `404` or `403`.
> 3. A `Viewer` receives neither `2xx` nor `5xx` on any `POST`/`PUT`/`PATCH`/`DELETE` endpoint, except the 3 explicitly allowlisted own-data endpoints (`/assistant/ask`, `/notifications/read-all`, `/notifications/settings`).

### 1.4 Layer 4 — Role Approval Limit Resolution (`PermissionService.cs`) & Known Defect

`Role.ApprovalLimit` (`decimal?`, `null` = unlimited) is resolved per request in `PermissionService.cs:33-38`:
```csharp
string[] approvals = [Permissions.JournalApprove, Permissions.PurchaseApprove, Permissions.PaymentsApprove, Permissions.SalesApprove];
var approverRoles = perms.Where(p => approvals.Contains(p.Permission)).Select(p => p.RoleId).ToHashSet();
var limits = grants.Where(g => approverRoles.Contains(g.RoleId)).Select(g => g.ApprovalLimit).ToList();
var unlimited = limits.Any(l => l is null);
var limit = unlimited || limits.Count == 0 ? null : limits.Max();
```
- **Verified Defect (`RBAC-DEF-1`):** `Permissions.InventoryApprove` (`inventory.approve`) is **missing** from the `approvals` array in `PermissionService.cs:34`, even though `StockAdjustmentService.ApproveAsync:138`, `StockTransferService.WriteOffShortageAsync:345`, and `LandedCostService.PostAsync:128` call `PurchasingSupport.EnsureWithinLimit(actor, amount, ...)`.
  - **Impact:** Works for the built-in `Administrator` and `Approver` template roles only because they also hold `journal.approve`/`purchase.approve`/`payments.approve`/`sales.approve` with `ApprovalLimit = null`. However, any **custom role** holding *only* `inventory.approve` (even with `ApprovalLimit = null` or `ApprovalLimit = 500000`) resolves `HasUnlimitedApproval = false, ApprovalLimit = null`, causing `EnsureWithinLimit` to reject **every** inventory adjustment, transit shortage write-off, or landed cost posting with `403 Forbidden`.
- **Single-Limit Sharing (`RBAC-LIM-1`):** A single numeric `Role.ApprovalLimit` applies across all 4 (intended 5) financial approval types; per-document-type limits on roles are handled only via `ApprovalWorkflow` amount bands (see `docs/erp-approval-matrix.md` §3 for the wiring gap).

---

## 2. Complete Permission Catalog (All 65 Codes)

Every permission code defined in `backend/src/Rajex.Domain/Identity/Permissions.cs` (`Permissions.All`) and exposed anonymously via `GET /api/v1/permissions`:

### 2.1 Organization, Security & Administration (7 Permissions)

| # | C# Constant | Exact Permission Code | Official Description (`Permissions.All`) | Primary Enforced Areas |
|---|---|---|---|---|
| 1 | `CompanyView` | `company.view` | View company, branches and settings | Company profile, branches, departments, FY/periods, module switches, security policy view, approval workflows list, currencies, approval inbox, MIS overview |
| 2 | `CompanyManage` | `company.manage` | Edit company settings, branches and departments | Company settings/approval toggles, branches, departments, optional module switches (`PUT /modules`), company 2FA policy (`PUT /security-policy`), workflows config, currencies/rates, system health (`/system/health`) |
| 3 | `FinancialYearManage` | `fy.manage` | Create financial years | Create FY, close FY (`+ period.close`), request year-end closing, reverse year-end closing (`+ journal.reverse`) |
| 4 | `PeriodClose` | `period.close` | Close and reopen accounting periods | Close/reopen accounting periods (`POST /periods/{id}/close|reopen`), close financial year (`+ fy.manage`) |
| 5 | `UsersView` | `users.view` | View users | Company user directory, role list, member sessions list, member 2FA status list |
| 6 | `UsersManage` | `users.manage` | Create, deactivate and assign users | Add user to company, update user role/branch grants, remove user from company, revoke member sessions, reset member 2FA |
| 7 | `RolesManage` | `roles.manage` | Create roles and change permissions | Create/update custom roles (`Administrator` system role is immutable), override workflow step role check in `WorkflowService` |

### 2.2 Finance, GL, Controlling, Budgets & Banking (14 Permissions)

| # | C# Constant | Exact Permission Code | Official Description (`Permissions.All`) | Primary Enforced Areas |
|---|---|---|---|---|
| 8 | `AccountsView` | `accounts.view` | View chart of accounts and cost centres | Chart of Accounts, Cost Centres, Profit Centres, Internal Orders, GL Clearings view (`+ journal.view`) |
| 9 | `AccountsManage` | `accounts.manage` | Create and edit accounts and cost centres | Manage CoA, Cost Centres, Profit Centres, Internal Orders, Bulk CSV/Tally XML master imports |
| 10 | `JournalView` | `journal.view` | View journals | Journals list/detail, pending accruals (`journals/auto-reversals`), maintenance cost ledger list, GL clearings view (`+ accounts.view`) |
| 11 | `JournalCreate` | `journal.create` | Create, edit and submit draft journals | Create/edit/submit manual journals, schedule accrual auto-reversal date, raise maintenance cost draft journal |
| 12 | `JournalApprove` | `journal.approve` | Approve or reject submitted journals (maker-checker) | Approve/reject journals (within `ApprovalLimit`), approve/reject year-end closings |
| 13 | `JournalPost` | `journal.post` | Post journals directly when approval is not required | Direct journal post (only when `Company.RequireJournalApproval == false`), GL open-item clearing & reversal (company-wide) |
| 14 | `JournalReverse` | `journal.reverse` | Reverse posted journals | Reverse posted manual journals, run due accrual auto-reversals (`POST journals/auto-reversals/run`), reverse year-end closing (`+ fy.manage`) |
| 15 | `ReportsView` | `reports.view` | View financial reports and dashboard | Trial Balance, P&L, Balance Sheet, Ledger, Cash Flow, Cash & Bank Book, Financial Ratios, Cost-Centre/Profit-Centre P&L, Sales Margin (`+ inventory.view`), Standard Cost Variance (`+ inventory.view`), Batch Genealogy & Production Yield (`+ inventory.view`), Rejection Rate (`+ quality.view`), MIS KPIs, Group Consolidation |
| 16 | `AuditView` | `audit.view` | View audit logs | Company-scoped audit log viewer (`GET /audit-logs`) |
| 17 | `BudgetView` | `budget.view` | View budgets and budget-versus-actual reports | Budgets list/detail, Budget vs Actual report |
| 18 | `BudgetManage` | `budget.manage` | Prepare budgets and their revisions and submit them for approval | Create/edit/submit/revise/cancel draft budgets |
| 19 | `BudgetApprove` | `budget.approve` | Approve or reject submitted budgets | Approve or return (reject) submitted budgets (maker-checker) |
| 20 | `BankView` | `bank.view` | View bank statements and bank reconciliation | Bank statements, bank matches, bank reconciliation summary |
| 21 | `BankReconcile` | `bank.reconcile` | Import bank statements and match them with the bank ledgers | Import CSV bank statements, auto/manual matching, unmatch |

### 2.3 Procurement & Accounts Payable (10 Permissions)

| # | C# Constant | Exact Permission Code | Official Description (`Permissions.All`) | Primary Enforced Areas |
|---|---|---|---|---|
| 22 | `SuppliersView` | `suppliers.view` | View suppliers and supplier ledgers | Supplier master, masked bank accounts (`••••1234`), supplier ledger, supplier scorecard |
| 23 | `SuppliersManage` | `suppliers.manage` | Create and edit suppliers | Create/update suppliers (does **not** expose/edit full bank account numbers) |
| 24 | `SuppliersBank` | `suppliers.bank` | See suppliers' full bank account numbers and request bank-account changes (a payment approver approves them) | Unmasked supplier bank account numbers, request new/changed supplier bank account (`POST suppliers/{id}/bank-accounts`) |
| 25 | `PurchaseView` | `purchase.view` | View requisitions, purchase orders, receipts, invoices and payments | PR, RFQ, Supplier Quotations, Purchase Contracts, PO & Amendments, GRN, Supplier Invoices, Debit Notes, Payments, Payment Proposals, Open Advances, Vendor Reconciliations, AP Reports |
| 26 | `PurchaseCreate` | `purchase.create` | Create and submit requisitions and purchase orders | PR create/submit/cancel, RFQ create/issue/score/award/cancel, Supplier Quotations, Purchase Contracts create/submit, PO create/submit, PO Amendments request/withdraw, Assistant draft PR (`+ inventory.view`) |
| 27 | `PurchaseApprove` | `purchase.approve` | Approve requisitions, purchase orders and invoice match exceptions | Approve/reject PR, Purchase Contracts, PO, PO Amendments, Supplier Invoice 3-way match exceptions, Supplier Debit Notes; cancel posted/approved purchase docs |
| 28 | `PurchaseReceive` | `purchase.receive` | Post and cancel goods receipts (GRN) | Create, post, and cancel Goods Receipts (GRNs) |
| 29 | `PurchaseInvoice` | `purchase.invoice` | Enter, post and cancel supplier invoices | Supplier Invoices create/post/cancel draft, Supplier Debit Notes create/submit, Vendor Statement Reconciliation (company-wide) |
| 30 | `PaymentsCreate` | `payments.create` | Create supplier payments | Supplier Payments create/submit, Payment Proposals create/submit/execute, Supplier Advance Adjustments (`POST .../adjustments`), Contra Vouchers create/submit, Customer Refunds create/submit |
| 31 | `PaymentsApprove` | `payments.approve` | Approve and post supplier payments | Approve/reject Supplier Payments, Payment Proposals, Supplier Bank Account changes, Supplier Advance Adjustment reversals, Contra Vouchers, TDS Challans, Customer Refunds; cancel posted payments/contra/refunds |

### 2.4 Sales, Distribution & Accounts Receivable (8 Permissions)

| # | C# Constant | Exact Permission Code | Official Description (`Permissions.All`) | Primary Enforced Areas |
|---|---|---|---|---|
| 32 | `CustomersView` | `customers.view` | View customers, salespersons and customer ledgers | Customer master, salespersons, customer ledger, CRM leads/tickets |
| 33 | `CustomersManage` | `customers.manage` | Create and edit customers, credit limits and salespersons | Create/update customers, credit limits, salespersons, CRM lead conversion |
| 34 | `SalesView` | `sales.view` | View quotations, sales orders, deliveries, invoices, receipts and notes | Quotations, Sales Contracts, SO, Deliveries, Pick Lists, Sales Invoices, Receipts, Collections/Dunning, Customer Notes, Price Lists, Service Contracts, Transport Shipments, AR Reports |
| 35 | `SalesCreate` | `sales.create` | Create and submit quotations and sales orders | Quotations, Sales Contracts create/submit, SO create/submit, Dunning runs & collection follow-up notes, Price Lists, Service Contracts draft/renew, CRM tickets |
| 36 | `SalesApprove` | `sales.approve` | Approve sales orders, credit-limit overrides and credit notes; cancel posted sales documents | Approve/reject SO (and credit-limit overrides), Sales Contracts, Sales Invoice credit holds, Customer Credit Notes; activate/cancel CRM Service Contracts; cancel dunning notices & posted sales docs |
| 37 | `SalesDeliver` | `sales.deliver` | Create, dispatch and confirm deliveries | Deliveries create/dispatch/confirm, Pick Lists create/confirm/cancel, Delivery Packages, Transport Shipments & POD |
| 38 | `SalesInvoice` | `sales.invoice` | Create and post sales invoices, credit notes and debit notes | Sales Invoices create/post, Customer Credit/Debit Notes create/submit, POS checkout, e-Invoice/e-Way Bill generation |
| 39 | `ReceiptsCreate` | `receipts.create` | Record and post customer receipts | Customer Receipts create/post/cancel |

### 2.5 Inventory, Manufacturing, Quality, Maintenance & PLM (11 Permissions)

| # | C# Constant | Exact Permission Code | Official Description (`Permissions.All`) | Primary Enforced Areas |
|---|---|---|---|---|
| 40 | `InventoryView` | `inventory.view` | View items, warehouses, stock balances and inventory reports | Items, categories, units, warehouses, bins, stock balances/availability/valuation, adjustments, transfers, cycle counts, landed costs, material reservations, BOMs, production orders, MRP, standard costs, SCM demand/reorder |
| 41 | `ItemsManage` | `items.manage` | Create and edit items, categories, units and warehouses | Item/category/unit/warehouse/bin masters, BOMs, Standard Cost roll-up/manual entry/cancel, SCM reorder point updates |
| 42 | `InventoryAdjust` | `inventory.adjust` | Create stock adjustments, opening stock and physical counts | Stock Adjustments create/submit, Cycle Count plans/sheets/submit, Landed Cost drafts, Production Order create/release/issue/complete/backflush/hold/resume/reschedule/reserve, Job Work |
| 43 | `InventoryApprove` | `inventory.approve` | Approve stock adjustments and cancel posted adjustments and transfers | Approve/reject Stock Adjustments, post Landed Cost vouchers, approve two-step Transfer Transit Shortage write-offs, cancel posted adjustments/transfers, release Standard Costs (`StandardCostService.ReleaseAsync`) |
| 44 | `InventoryTransfer` | `inventory.transfer` | Transfer stock between warehouses | One-step and two-step Stock Transfers create/update/dispatch/receive |
| 45 | `ShopFloorManage` | `shopfloor.manage` | Maintain work centres and routings, and record production confirmations and downtime | Work centres, routings, shop-floor production confirmations, downtime logging, OEE/variance tracking |
| 46 | `QualityView` | `quality.view` | View inspection lots, non-conformances, CAPA and calibration | Inspection plans/lots, NCRs/CAPA, gauges/calibration, quality summary, rejection-rate report (`+ reports.view`) |
| 47 | `QualityManage` | `quality.manage` | Record inspections and decisions, raise and close non-conformances, record calibrations | Inspection plans, create lots, record characteristic results, usage decisions (`DecideAsync`), release blocked stock (`ReleaseBlockedAsync`), NCR/CAPA create/complete/close, gauge calibration |
| 48 | `MaintenanceView` | `maintenance.view` | View equipment, maintenance plans and work orders | Equipment register, preventive plans, maintenance work orders, MTTR/MTBF reports |
| 49 | `MaintenanceManage` | `maintenance.manage` | Maintain equipment and plans, and raise, work and close maintenance work orders | Equipment, preventive plans, work order lifecycle (create/start/complete/cancel), work-order spare reservations (`+ inventory.view`) |
| 50 | `PlmManage` | `plm.manage` | Raise, submit and implement engineering changes to BOMs, and put BOMs under change control | BOM change-control toggle, ECO create/update/submit/implement/cancel |
| 51 | `PlmApprove` | `plm.approve` | Approve or reject engineering changes raised by others | Approve or reject submitted ECOs (`EngineeringChangeService.DecideAsync`, maker-checker) |

### 2.6 Tax Compliance (3 Permissions)

| # | C# Constant | Exact Permission Code | Official Description (`Permissions.All`) | Primary Enforced Areas |
|---|---|---|---|---|
| 52 | `TaxView` | `tax.view` | View tax configuration, GST and TDS registers and reports | Tax settings, GST slabs, TDS sections, GSTR-1/3B/2B compliance reports, GST & TDS registers, ITC-04 |
| 53 | `TaxManage` | `tax.manage` | Configure GST rate slabs, TDS sections and tax settings | Configure company tax settings, GST slabs, TDS sections/rates, RCM/TCS rules |
| 54 | `TdsDeposit` | `tds.deposit` | Record TDS challans (deposits of tax deducted) | Create and submit TDS Challans (approval uses `payments.approve`) |

### 2.7 HR & Payroll (8 Permissions)

| # | C# Constant | Exact Permission Code | Official Description (`Permissions.All`) | Primary Enforced Areas |
|---|---|---|---|---|
| 55 | `HrView` | `hr.view` | View the employee directory, designations and employment history | Employee directory (non-PII fields), designations, employment events, shift rosters, training records |
| 56 | `HrManage` | `hr.manage` | Create and edit employees and designations; record exits and reinstatements | Employee & designation masters, exits/reinstatements, shifts, training courses/records |
| 57 | `HrPersonal` | `hr.personal` | View and edit employees' personal, statutory-ID and bank details | View/edit 12 personal/statutory/bank fields on Employee; view PAN/UAN/masked bank on payslips; export salary bank-transfer CSV (`+ payroll.view`); export PF ECR & ESI return files (`+ payroll.view`) |
| 58 | `HrAttendance` | `hr.attendance` | Mark attendance, record leave applications and allocate leave | Attendance marking, leave allocation/application/withdrawal, weekly timesheets create/submit |
| 59 | `HrApprove` | `hr.approve` | Approve or reject leave; lock and unlock attendance months | Approve/reject/cancel approved leave, lock/unlock attendance months (company-wide), approve/reject submitted timesheets |
| 60 | `PayrollView` | `payroll.view` | View pay components, employees' salary structures and payroll | Pay components, salary structures, payroll runs/payslips, advances, reimbursements, provisions, settlements, statutory return settings/previews |
| 61 | `PayrollManage` | `payroll.manage` | Set up pay components and salary structures; prepare payroll, advances and reimbursements; record salary payments | Pay components, salary revisions, prepare/submit payroll runs, queue payslip emails, record salary payments, record advances/reimbursements, prepare provisions & F&F settlements, configure PF/ESI mappings |
| 62 | `PayrollApprove` | `payroll.approve` | Approve payroll runs, employee advances and reimbursements; cancel approved payroll | Approve/reject/cancel Payroll Runs, Employee Advances, Reimbursements, Full & Final Settlements, and post Provision Runs (maker-checker) |

### 2.8 Fixed Assets (3 Permissions)

| # | C# Constant | Exact Permission Code | Official Description (`Permissions.All`) | Primary Enforced Areas |
|---|---|---|---|---|
| 63 | `AssetsView` | `assets.view` | View fixed assets, categories, depreciation and asset reports | Asset register, categories, asset transactions, depreciation runs, asset physical verifications, asset/tax-block reports |
| 64 | `AssetsManage` | `assets.manage` | Register assets and categories; request capitalisation, transfers, impairment, disposal and revisions; prepare depreciation | Asset & category masters, request transactions (capitalisation, transfer, impairment, disposal, revision), prepare depreciation runs, run asset physical verification count sheets |
| 65 | `AssetsApprove` | `assets.approve` | Approve asset transactions and post or reverse depreciation | Approve/reject asset transactions, post/reverse depreciation runs (maker-checker) |

---

## 3. All 17 Template Roles & Permission Matrix

Created automatically for every new company in `CompanyService.CreateAsync` from `Permissions.TemplateRoles` (`Permissions.cs:142-164`). Only `Administrator` has `IsSystem = true` (immutable via `UserAdminService.SaveRoleAsync:162`, and at least one active all-branch `Administrator` must remain per `EnsureAdministratorRemainsAsync:130-136`). All other 16 template roles can be edited or supplemented with custom company-scoped roles (`roles.manage`).

| # | Template Role | Perm Count | `IsSystem` | Default `ApprovalLimit` | Exact Permission Set (`Permissions.cs:142-164`) |
|---|---|---|---|---|---|
| 1 | **Administrator** | 65 (All) | `true` | `null` (Unlimited) | All 65 codes in `Permissions.All` |
| 2 | **Accountant** | 25 | `false` | `null` | `company.view`, `accounts.view`, `accounts.manage`, `journal.view`, `journal.create`, `journal.post`, `reports.view`, `suppliers.view`, `suppliers.manage`, `suppliers.bank`, `purchase.view`, `purchase.invoice`, `payments.create`, `customers.view`, `customers.manage`, `sales.view`, `sales.invoice`, `receipts.create`, `inventory.view`, `tax.view`, `tds.deposit`, `budget.view`, `budget.manage`, `bank.view`, `bank.reconcile` |
| 3 | **Approver** | 19 | `false` | `null` (Unlimited) | `company.view`, `accounts.view`, `journal.view`, `journal.approve`, `journal.reverse`, `reports.view`, `suppliers.view`, `purchase.view`, `purchase.approve`, `payments.approve`, `customers.view`, `sales.view`, `sales.approve`, `inventory.view`, `inventory.approve`, `tax.view`, `budget.view`, `budget.approve`, `bank.view` |
| 4 | **Viewer** | 14 | `false` | `null` | `company.view`, `accounts.view`, `journal.view`, `reports.view`, `suppliers.view`, `purchase.view`, `customers.view`, `sales.view`, `inventory.view`, `tax.view`, `budget.view`, `bank.view`, `quality.view`, `maintenance.view` |
| 5 | **Purchaser** | 7 | `false` | `null` | `company.view`, `accounts.view`, `suppliers.view`, `suppliers.manage`, `purchase.view`, `purchase.create`, `inventory.view` |
| 6 | **Storekeeper** | 8 | `false` | `null` | `company.view`, `suppliers.view`, `purchase.view`, `purchase.receive`, `inventory.view`, `items.manage`, `inventory.adjust`, `inventory.transfer` |
| 7 | **Sales** | 7 | `false` | `null` | `company.view`, `accounts.view`, `customers.view`, `customers.manage`, `sales.view`, `sales.create`, `inventory.view` |
| 8 | **Dispatcher** | 5 | `false` | `null` | `company.view`, `customers.view`, `sales.view`, `sales.deliver`, `inventory.view` |
| 9 | **HR** | 6 | `false` | `null` | `company.view`, `hr.view`, `hr.manage`, `hr.personal`, `hr.attendance`, `hr.approve` |
| 10 | **Payroll** | 5 | `false` | `null` | `company.view`, `accounts.view`, `hr.view`, `payroll.view`, `payroll.manage` |
| 11 | **Payroll approver** | 5 | `false` | `null` | `company.view`, `accounts.view`, `hr.view`, `payroll.view`, `payroll.approve` |
| 12 | **Asset manager** | 7 | `false` | `null` | `company.view`, `accounts.view`, `suppliers.view`, `customers.view`, `hr.view`, `assets.view`, `assets.manage` |
| 13 | **Asset approver** | 4 | `false` | `null` | `company.view`, `accounts.view`, `assets.view`, `assets.approve` |
| 14 | **Production** | 5 | `false` | `null` | `company.view`, `inventory.view`, `shopfloor.manage`, `quality.view`, `maintenance.view` |
| 15 | **Quality** | 6 | `false` | `null` | `company.view`, `inventory.view`, `suppliers.view`, `purchase.view`, `quality.view`, `quality.manage` |
| 16 | **Maintenance** | 5 | `false` | `null` | `company.view`, `inventory.view`, `assets.view`, `maintenance.view`, `maintenance.manage` |
| 17 | **Engineering** | 4 | `false` | `null` | `company.view`, `inventory.view`, `plm.manage`, `plm.approve` |

### 3.1 Functional Coverage Cross-Check Across Template Roles

| Capability Domain | Create / Execute Roles | Approve / Release Roles | View-Only / Cross-Read Roles |
|---|---|---|---|
| **Org / Admin / Tax Config / Period Close / Audit** | Administrator | Administrator | Viewer (`company.view`, `tax.view`) |
| **Journals & Accruals** | Accountant, Administrator | Approver, Administrator | Viewer (`journal.view`, `reports.view`) |
| **Budgets** | Accountant, Administrator | Approver, Administrator | Viewer |
| **Bank Reconciliation** | Accountant, Administrator | — (reconciliation matches; no approval gate) | Approver, Viewer |
| **Procurement (PR/RFQ/PO/Contracts)** | Purchaser, Administrator | Approver, Administrator | Accountant, Storekeeper, Quality, Viewer |
| **Goods Receipt (GRN)** | Storekeeper, Administrator | Approver (cancel posted) | Accountant, Purchaser, Quality, Viewer |
| **Supplier Bills / Debit Notes / Recon** | Accountant, Administrator | Approver, Administrator | Purchaser, Viewer |
| **Supplier Bank Accounts** | Accountant (`suppliers.bank`), Administrator | Approver (`payments.approve`), Administrator | Others with `suppliers.view` see masked `••••1234` |
| **Supplier Payments / Proposals / Contra / TDS** | Accountant, Administrator | Approver, Administrator | Viewer |
| **Sales Quotes / SO / Contracts / Dunning** | Sales, Administrator | Approver, Administrator | Accountant, Dispatcher, Viewer |
| **Deliveries / Pick-Pack / Shipments** | Dispatcher, Administrator | Approver (cancel posted) | Sales, Accountant, Viewer |
| **Sales Invoices / Credit Notes / Receipts** | Accountant, Administrator | Approver, Administrator | Sales, Dispatcher, Viewer |
| **Inventory / Adjustments / Transfers / Standard Cost** | Storekeeper, Administrator | Approver (`inventory.approve`), Administrator | Accountant, Purchaser, Sales, Dispatcher, Production, Quality, Maintenance, Engineering, Viewer |
| **Shop Floor (Work Centres / Routings / Confirmations)** | Production, Administrator | — (production orders use `inventory.adjust`) | *(Note: `Production` template lacks `inventory.adjust`, so it cannot create/release/complete production orders without an extra role!)* |
| **Quality (Lots / Usage Decision / NCR / CAPA / Gauges)** | Quality, Administrator | Quality (`quality.manage` decides & releases blocked) | Production, Viewer |
| **Maintenance (Equipment / Plans / WOs / Spares)** | Maintenance (`maintenance.manage`), Storekeeper (`inventory.adjust` for spares), Accountant (`journal.create` for cost GL) | Approver (spares adjustment & cost journal) | Production, Viewer |
| **PLM (BOM Change Control / ECO)** | Engineering (`plm.manage`), Administrator | Engineering (`plm.approve`), Administrator | — |
| **HR (Employees / PII / Leave / Timesheets)** | HR (`hr.manage`, `hr.personal`, `hr.attendance`), Administrator | HR (`hr.approve`), Administrator | Payroll, Payroll approver, Asset manager (`hr.view` non-PII only) |
| **Payroll (Runs / Advances / Claims / Settlements / ECR)** | Payroll (`payroll.manage`), Administrator *(needs `hr.personal` added for bank CSV / PF ECR / ESI returns)* | Payroll approver (`payroll.approve`), Administrator | — |
| **Fixed Assets & Depreciation** | Asset manager (`assets.manage`), Administrator | Asset approver (`assets.approve`), Administrator | Maintenance (`assets.view`) |

> **Template Role Usability Notes (Verified in `Permissions.cs`):**
> 1. `Payroll` template does **not** include `hr.personal`, so a user with only the `Payroll` role can prepare payroll and view net pay, but **cannot** export the salary bank-transfer CSV or PF ECR / ESI return files (`PayrollDistributionService.cs:66`, `StatutoryReturnService.cs:99`) unless also granted a role with `hr.personal` (deliberate privacy boundary, verified by `StatutoryReturnTests` and `P9ReportsHrTests`).
> 2. `Production` template has `shopfloor.manage` + `inventory.view`, but **not** `inventory.adjust`; therefore it can maintain work centres/routings and record shop-floor confirmations, whereas creating/releasing/issuing/completing/holding production orders requires `inventory.adjust` (currently held by `Storekeeper` and `Administrator`).
> 3. `Viewer` template includes `quality.view` and `maintenance.view`, but omits `hr.view`, `payroll.view`, `assets.view`, `users.view`, and `audit.view` (least-privilege protection for HR, payroll, assets, and security logs).
> 4. Existing companies migrated onto `G3SupplierBank` (`20261219210444_G3SupplierBank.cs:84`) automatically back-filled `suppliers.bank` only onto the `Administrator` role (whereas new companies also assign it to `Accountant`). Existing production companies must explicitly grant `suppliers.bank` to their `Accountant` role if desired.

---

## 4. Sensitive PII & Bank Field Protection

### 4.1 Employee PII, Statutory IDs & Bank Details (`hr.personal`)

| Protection Mechanism | Exact Behavior | Source Evidence |
|---|---|---|
| **12 Protected Fields** | `DateOfBirth`, `Gender`, `PersonalEmail`, `PersonalPhone`, `Address`, `EmergencyContact`, `Pan`, `Uan`, `EsiNumber`, `BankName`, `BankAccountNumber`, `BankIfsc`. **Aadhaar numbers are deliberately not stored anywhere in the schema.** | `backend/src/Rajex.Domain/Hr/Hr.cs:20,40`; `EmployeeService.cs:16-20` |
| **Read Redaction (Employee API)** | `GET /employees` and `GET /employees/{id}` require `hr.view` and return `Personal = null` unless `actor.Has(Permissions.HrPersonal)`. | `EmployeeService.cs:322-327` |
| **Write Gate (Employee API)** | `EmployeeService.SaveAsync` requires `hr.manage`; if `input.Personal != null`, it additionally enforces `actor.Require(Permissions.HrPersonal)` (`403`). Passing `Personal = null` updates organizational fields without touching personal data. | `EmployeeService.cs:117-118` |
| **Payslip Masking & Redaction** | `PayrollService.PayslipAsync` (`payroll.view`) populates `Pan`, `Uan`, and masked `BankAccountNumber` (`XXXX1234`) **only** when `actor.Has(Permissions.HrPersonal)`; otherwise all three are `null`. | `PayrollService.cs:42,753-756` |
| **Payslip E-mail Stripping** | `PayrollDistributionService.QueueEmailsAsync` explicitly constructs a stripped actor (`actor with { Permissions = ...Where(p => p != Permissions.HrPersonal) }`) before generating PDFs for email, ensuring PAN, UAN, and bank accounts are **never** sent over unencrypted SMTP email. | `PayrollDistributionService.cs:145,163,170` |
| **Salary Bank-Transfer CSV** | `PayrollDistributionService.BankTransferAsync` requires **both** `payroll.view` AND `hr.personal` AND company-wide branch scope (`BranchScope == null`). Every download is audited (`payroll.bank_file_exported`) with counts/totals only (no account numbers). | `PayrollDistributionService.cs:65-67,88-93` |
| **PF ECR & ESI Statutory Files** | `StatutoryReturnService` requires **both** `payroll.view` AND `hr.personal` (files contain UAN / ESI IP numbers). Missing or malformed UAN (12 digits) / IP (10 digits) are excluded into an exceptions list. Downloads are audited (`payroll.pf_ecr_exported`, `payroll.esi_return_exported`). | `StatutoryReturnService.cs:32,99`; `docs/ENTERPRISE_UPGRADE.md:488-489` |
| **Audit Log Redaction** | Personal, statutory-ID, bank, and salary amounts are **never** written into `audit_logs.data` (verified by `HrTests.Audit_log_does_not_contain_personal_values` and `SalaryTests.Salary_amounts_stay_out_of_the_audit_log_and_branch_scope_applies`). | `EmployeeService.cs:40`; `HrTests.cs:179`; `SalaryTests.cs:150` |

### 4.2 Supplier Bank Account Details (`suppliers.bank` + `payments.approve`)

| Protection Mechanism | Exact Behavior | Source Evidence |
|---|---|---|
| **Server-Side Masking** | `SupplierBankService.ListAsync` (`suppliers.view`) masks account numbers on the server (`Mask()`: bullets + last 4 digits, e.g. `••••••••5678`, `Masked = true`) unless `actor.Has(Permissions.SuppliersBank)`. | `SupplierBankService.cs:14,27-41` |
| **Request Gate & Format Validation** | `POST suppliers/{id}/bank-accounts` requires `suppliers.bank`. Enforces IFSC regex `^[A-Z]{4}0[A-Z0-9]{6}$` and account regex `^[0-9A-Z]{6,34}$`. Unique filtered index allows at most one `Pending` and one `Active` row per supplier. | `SupplierBankService.cs:24-25,43-69`; `20261219210444_G3SupplierBank.cs` |
| **Dual-Control Approval** | `POST .../approve` and `/reject` require `payments.approve` AND `row.RequestedBy != actor.UserId` (`403 Forbidden`). Approval supersedes the previous `Active` row inside the same DB transaction. | `SupplierBankService.cs:71-103` |
| **Database Trigger Guard** | PostgreSQL check constraints validate IFSC/account format and `decided_by <> requested_by`; trigger `trg_supplier_bank_accounts_guard` (`rajex_guard_supplier_bank_account`) forbids deletes, freezes account fields, and locks final decisions (`ledger_integrity`). | `20261219210444_G3SupplierBank.cs`; `SupplierBankTests.cs` |
| **Audit Redaction** | Events `supplier_bank.requested`, `supplier_bank.approved`, and `supplier_bank.rejected` store `Mask(AccountNumber)` only — full account numbers are never written to `audit_logs` (asserted in `SupplierBankTests`). | `SupplierBankService.cs:65,98-99` |

---

## 5. Segregation of Duties (SoD) Gap Analysis

### 5.1 Current State: Runtime Maker-Checker vs. Static SoD

| Dimension | Current Implementation Status | Assessment |
|---|---|---|
| **Runtime Transaction Maker-Checker** | **Implemented across 25+ approval workflows** — enforces `CreatedBy != actor.UserId` (and `SubmittedBy != actor.UserId` or `RequestedBy != actor.UserId`) at approval time, plus DB check constraints on `supplier_bank_accounts` and immutable triggers on posted records. | **Strong** when company approval toggles (`RequireJournalApproval`, `RequirePurchaseApproval`, `RequirePaymentApproval`, `RequireStockAdjustmentApproval`, `RequireSalesOrderApproval`) are enabled. |
| **Static Role-Definition SoD Checks (`SEC-3`)** | **Not Implemented.** `UserAdminService.SaveRoleAsync` (`UserAdminService.cs:146-171`) validates only that permission codes exist in `Permissions.All` and `ApprovalLimit >= 0`. It allows a single custom role to combine mutually incompatible permissions (e.g., `payments.create` + `payments.approve` + `suppliers.bank`). | **Gap (`SEC-3`)** — A compromised or misconfigured role can accumulate toxic combinations; even if runtime maker-checker prevents self-approval of one document, two users sharing the same overly broad role can collude or execute full-cycle fraud (e.g., create supplier + change bank + enter non-PO bill + post payment). |
| **Static User-Role Assignment SoD Checks (`SEC-3`)** | **Not Implemented.** `UserAdminService.AddAsync` and `SetRolesAsync` (`UserAdminService.cs:31-70`) allow assigning multiple conflicting roles to one user (e.g., `Accountant` + `Approver`, `Payroll` + `Payroll approver`, `Asset manager` + `Asset approver`) with no warning, block, or audit flag. | **Gap (`SEC-3`)** — No SoD violation report exists for external auditors (ISO/SOC 2/IFC audits). |
| **Built-In Template Role SoD Overlaps** | 1. **`Administrator`**: holds all 65 permissions (by design for break-glass/setup, but should not be used for routine operational posting).<br>2. **`Engineering`**: bundles `plm.manage` + `plm.approve` (relies purely on runtime `SubmittedBy != actor.UserId`).<br>3. **`HR`**: bundles `hr.manage` + `hr.personal` + `hr.attendance` + `hr.approve` (relies purely on runtime `CreatedBy/SubmittedBy != actor.UserId`).<br>4. **`Accountant`**: combines `suppliers.manage` + `suppliers.bank` + `purchase.invoice` + `payments.create` + `bank.reconcile` (payment approval and bank approval are properly separated to `Approver`, and GRN is separated to `Storekeeper`, but non-PO bills + bank reconciliation + supplier maintenance sit in one role).<br>5. **`Storekeeper`**: combines `purchase.receive` (GRN) + `inventory.adjust` + `items.manage` (adjustment approval is separated to `Approver`, so shrinkage write-offs require approval when toggle is on). | **Medium Risk** — Recommend splitting `HR` into `HR` / `HR approver`, splitting `Engineering` into `Engineering` / `Engineering approver`, and restricting `Administrator` to system setup & break-glass. |
| **Approval Toggle Bypass Risk** | Five company-level boolean flags (`RequireJournalApproval`, `RequirePurchaseApproval`, `RequirePaymentApproval`, `RequireSalesOrderApproval`, `RequireStockAdjustmentApproval`) can be turned off by any user with `company.manage` without second-person approval (though audited via `company.updated` with `before`/`after` values). | **Medium Risk** — Monitor `company.updated` in `audit_logs` for any disabling of approval toggles; keep all 4 default-true toggles enabled in production. |

### 5.2 Proposed Static SoD Conflict Matrix (Target Remediation for `SEC-3`)

To close `SEC-3`, implement a read-only **SoD Risk Report** (`GET /companies/{id}/security/sod-conflicts`, `audit.view` / `users.view`) and optional **Enforce/Warn on Role & User Save** rules in `UserAdminService` covering these toxic permission combinations:

| Rule ID | Severity | Conflicting Permission A | Conflicting Permission B | Fraud / Compliance Risk | Current Built-In Template Exposure |
|---|---|---|---|---|---|
| `SOD-01` | **Critical** | `payments.create` | `payments.approve` | Disbursement self-approval / collusion | `Administrator` only |
| `SOD-02` | **Critical** | `suppliers.bank` | `payments.approve` | Redirect supplier bank details & approve payout | `Administrator` only |
| `SOD-03` | **Critical** | `suppliers.manage` | `payments.approve` | Fictitious vendor creation & payment release | `Administrator` only |
| `SOD-04` | **Critical** | `purchase.create` | `purchase.approve` | Unauthorized procurement commitment | `Administrator` only |
| `SOD-05` | **Critical** | `purchase.invoice` | `purchase.receive` | Record phantom receipt & post matching bill | `Administrator` only |
| `SOD-06` | **Critical** | `journal.create` | `journal.approve` | Unauthorized manual GL adjustment | `Administrator` only |
| `SOD-07` | **Critical** | `payroll.manage` | `payroll.approve` | Ghost employee / inflated salary payout | `Administrator` only |
| `SOD-08` | **High** | `hr.manage` | `payroll.manage` | Create fictitious employee & run payroll | `Administrator` only |
| `SOD-09` | **High** | `payments.create` / `receipts.create` | `bank.reconcile` | Conceal cash/bank misappropriation during BRS | `Administrator`, **`Accountant`** |
| `SOD-10` | **High** | `sales.create` / `sales.invoice` | `sales.approve` | Bypass customer credit limits or issue unauthorized credit notes | `Administrator` only |
| `SOD-11` | **High** | `inventory.adjust` | `inventory.approve` | Write off stolen inventory without review | `Administrator` only |
| `SOD-12` | **High** | `assets.manage` | `assets.approve` | Unauthorized asset disposal/write-off | `Administrator` only |
| `SOD-13` | **High** | `users.manage` / `roles.manage` | Any transactional `*create` / `*approve` | Self-grant permissions to bypass controls | `Administrator` only |
| `SOD-14` | **Medium** | `plm.manage` | `plm.approve` | Alter controlled BOM without independent engineering review | `Administrator`, **`Engineering`** |
| `SOD-15` | **Medium** | `hr.attendance` | `hr.approve` | Approve own leave / lock attendance / approve timesheets | `Administrator`, **`HR`** |
| `SOD-16` | **Medium** | `budget.manage` | `budget.approve` | Modify budget ceiling and self-approve | `Administrator` only |
