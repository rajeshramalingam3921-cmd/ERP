# Phase 9 — Reports and HR

_Migration: `P9ReportsHr` (`20261211140447_P9ReportsHr`). No new permissions: the features use the existing `reports.view`,
`inventory.view`, `purchase.view`, `sales.view`, `assets.view`, `payroll.view`, `payroll.manage`, `payroll.approve` and
`hr.personal` permissions, so no role back-fill is needed._

## Delivered

| Area | Delivered and its rules |
|---|---|
| Exports of print-only reports | CSV, Excel and PDF for inventory movement, stock availability, slow-moving stock, batch expiry, GRNI, PO variance, supplier ledger, customer ledger, pending sales orders, asset movement and tax depreciation. Built with the Phase 7 export framework (`ReportExport.FileAsync`) from the same rows as the screen, on the same endpoint (`?format=csv\|xlsx\|pdf`), so the permission and branch checks are exactly the screen's. Running-balance reports export opening and closing rows; GRNI exports the ledger reconciliation rows; tax depreciation is titled as a working aid for review by a tax professional. |
| General-ledger paging | The account ledger no longer stops at 5,000 lines. `page` and `pageSize` (1–5,000, default 500) with stable ordering (date, posting time, journal, line). Each page carries the balance brought forward (opening + every earlier line of the period, summed in the database) and carried forward; totals and the closing balance always cover the whole period. The screen has a lines-per-page choice, Previous/Next, "Brought forward from page N" and "Carried forward to page N+1" rows. |
| Ledger downloads | Downloads contain every line of the period, read in 5,000-line batches with the running balance carried across batches. Limits: 2,00,000 lines for CSV/Excel and 20,000 for PDF; a longer ledger is **refused** with `report.too_large` (choose a shorter period), never cut short. The screen says so. Supplier and customer ledgers had no cap, so they were not changed. |
| Provision rules | One rule per company for gratuity and one for leave encashment (`PUT provision-rules/{Gratuity\|LeaveEncashment}`, payroll.manage). Every value is the company's: days per year, divisor, eligibility years, whether to provide before eligibility, how service years count (exact / completed / round up from N months), maximum amount, wage components (earning components only), leave type and maximum days for encashment, expense and provision ledgers (active, non-control ledgers). Nothing is pre-filled or hardcoded; every screen, response and export says the figures need professional review. |
| Provision report | Per-employee wage, service, leave days, eligibility, required liability, amount held on the provision ledger for that employee and the change, with CSV/Excel/PDF. Company-wide (payroll.view). Exited employees are measured at their exit date; employees with an approved or paid settlement need nothing further. |
| Provision runs | Prepared monthly or on demand as of a date (payroll.manage, idempotency key), posted by a **different** user with payroll.approve. Posting recomputes, then posts only the change since the last run: Dr expense / Cr provision (a decrease releases it), one journal per branch, provision lines carrying the employee as party so the per-employee balance is the ledger itself. One draft per kind; a run cannot be dated before the latest posted run; only the latest posted run can be reversed (journal reversal, reason required); a repeated post returns the existing result. Database triggers keep lines of a posted run immutable. |
| Full-and-final settlement | For an exited employee: salary for the days not covered by payroll (from the salary structure for the exit month), leave encashment and gratuity from the rules (eligibility applied strictly for payment; overrides allowed only with a reason), recovery of outstanding advances (capped so the net is never negative), and up to 20 other earnings and deductions. Workflow: draft → submit → approve by a different user with payroll.approve (rechecks exit, payroll coverage and advances) → pay → (cancel payment). Approval posts one journal: gratuity and encashment use the employee's provision balance first and charge only the rest to expense (or release a surplus), deductions and recoveries are credited, and the net goes to salaries payable with the employee as party; encashed leave is debited from the leave ledger. Payment uses the existing pattern (idempotency key, Dr payable / Cr bank). Cancelling an approved settlement reverses the journal and restores leave and advances; a paid one must have its payment cancelled first. **One settlement per exit**: a filtered unique index on (employee, exit date) among non-cancelled settlements plus a 409 pre-check; reinstatement is refused while a settlement exists; payroll for the exit month refuses to pay salary days the settlement pays, and the settlement refuses salary days a payroll already paid. Printable statement PDF. |
| Bank salary-transfer file | For an approved payroll run only, users with **payroll.view and hr.personal**, company-wide. JSON preview and a generic CSV (employee code, name, bank name, account number, IFSC, amount, reference `SAL{yyyyMM}-{code}`), unpaid payslips only by default. Employees without valid bank details (IFSC format checked) are listed as missing, not guessed. `Cache-Control: no-store`; every download is audited without the bank details. No bank-specific format: each bank publishes its own bulk-payment layout, and converting to one needs that bank's specification (said on screen and in the API). Nothing is sent to a bank. |
| Payslip e-mail | For an approved payroll run (payroll.manage). Each payslip PDF is queued once in the existing e-mail outbox (unique per payslip, run row locked), to the work e-mail or else the personal e-mail, and sent by the existing dispatcher and SMTP sender. The e-mailed PDF leaves out PAN, UAN and bank account. A retried request never queues twice; "Retry failed" re-queues the same failed messages. With no e-mail provider configured messages stay **Queued** and are never reported as sent (the outbox health check no longer reports them as stuck in that case). The run screen shows per-employee status (not queued, no address, queued, sent, failed), masked address, attempts and last error. "Sent" means the provider accepted the message, not that the employee received it. |
| Web UI | Export buttons on the eleven reports; ledger pager; People → Provisions (rule form, per-employee report with exports, runs list and run detail with post/reverse/recalculate/discard); People → Full & final (list, new/edit form, detail with submit/approve/return/pay/cancel payment/cancel and statement PDF); bank-transfer and payslip e-mail panels on the payroll run screen (the bank panel only for users with hr.personal). |

## Deliberately left out, and why

- **Bank-specific transfer formats.** Each bank defines its own layout; building one without the bank's specification would be guesswork. The generic CSV is for review or re-keying.
- **Statutory rates, divisors, eligibility periods and ceilings.** They change and depend on the establishment; the company enters its own rule and has it reviewed.
- **Actuarial valuation.** The provision is a simple accrual from the rule, not an actuarial (projected-unit-credit) valuation; the review notice says so.
- **Proof of e-mail delivery.** No SMTP provider exists in the build environment, so real delivery was not exercised; only the queued state and the dispatcher's refusal to claim delivery were tested.
- **Approval notifications for provision runs and settlements.** The Phase 7 notification processor only knows the existing audit actions; adding new ones was left out to keep shared files small.

## Known limitations

- Provision opening balances taken over from another system must be posted per employee (journal lines with the employee as party on the provision ledger); an unassigned balance is not attributed to anyone.
- Ledger pages are read independently; postings made between two page requests can shift lines between pages (the closing balance is always current).
- Payslip e-mails already queued are not withdrawn if the payroll run is later cancelled.
- A settlement uses the employee's current salary structure for the exit month and the leave balance at approval; changes after approval need a cancel and a new settlement.
- Reinstating an employee is blocked while a non-cancelled settlement exists for that exit.

## Migration hand-written SQL

The custom block sits at the **end** of `Up()` (not the top) because its triggers are on tables the same migration creates. `Down()` drops both triggers and functions first.

```csharp
            // P9-CUSTOM-SQL BEGIN
            // Must run after the CREATE TABLE statements above (the triggers are on tables this migration creates).
            // No permission back-fill is needed: these features use the existing payroll.* and hr.personal permissions.
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION rajex_guard_provision_lines() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP = 'UPDATE' THEN
                        RAISE EXCEPTION 'ledger_integrity: provision lines are immutable';
                    END IF;
                    IF EXISTS (SELECT 1 FROM provision_runs r WHERE r.id = OLD.provision_run_id AND r.status <> 'Draft') THEN
                        RAISE EXCEPTION 'ledger_integrity: lines of a posted provision run cannot be deleted';
                    END IF;
                    RETURN OLD;
                END $$;
                CREATE TRIGGER trg_provision_lines_guard BEFORE UPDATE OR DELETE ON provision_lines FOR EACH ROW EXECUTE FUNCTION rajex_guard_provision_lines();

                CREATE OR REPLACE FUNCTION rajex_guard_final_settlement_lines() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP = 'UPDATE' THEN
                        -- Only the provision used, set once when the settlement is approved and posted.
                        IF OLD.provision_used <> 0 OR (to_jsonb(NEW) - 'provision_used') <> (to_jsonb(OLD) - 'provision_used') THEN
                            RAISE EXCEPTION 'ledger_integrity: settlement lines are immutable';
                        END IF;
                        RETURN NEW;
                    END IF;
                    IF EXISTS (SELECT 1 FROM final_settlements s WHERE s.id = OLD.final_settlement_id AND s.status <> 'Draft') THEN
                        RAISE EXCEPTION 'ledger_integrity: lines of a submitted settlement cannot be deleted';
                    END IF;
                    RETURN OLD;
                END $$;
                CREATE TRIGGER trg_final_settlement_lines_guard BEFORE UPDATE OR DELETE ON final_settlement_lines FOR EACH ROW EXECUTE FUNCTION rajex_guard_final_settlement_lines();
                """);
            // P9-CUSTOM-SQL END
```

## Tests run (actual results, 2026-12-11)

| Check | Result |
|---|---|
| `dotnet build -warnaserror` (backend) | 0 warnings, 0 errors |
| `dotnet test` (full backend suite, PostgreSQL) | **315 passed, 0 failed** (was 300; 6 new integration tests in `P9ReportsHrTests` and 9 new unit cases in `ProvisionCalculatorTests`) |
| `npm ci` | 315 packages installed |
| `npm run lint` | clean |
| `npx tsc --noEmit` | clean |
| `npm run build` | succeeded |
| Playwright, fresh database, API on 5184 and web on 3184, whole suite (`p9-reports-hr.spec.ts`, `accounting.spec.ts` and all other specs) | **20 passed, 0 failed** |

An earlier Playwright run against a reused database failed only in `accounting.spec.ts`, which creates a company with the fixed code
`E2EDEMO` and so needs a fresh database; the rerun on a fresh database passed. A run before that showed that a new payroll-run
button named "Send payslips by e-mail" made `hr-assets.spec.ts`'s `Payslip` button lookup ambiguous; the button was renamed
"Send by e-mail" and the suite passed.

New integration tests cover: all eleven exports in three formats and 403 without the screen permission; ledger paging across three
pages with balances carried, page-size validation and an uncapped CSV; provision rule validation, report figures, idempotent run
creation, self-posting refused, change-only second run, reversal rules and trigger protection; the settlement workflow, figures,
provision use, leave and advance effects, one-per-exit, payment idempotency, cancellation and the payroll refusal; the bank file's
permission, rows, missing list, CSV content, audit without bank details and unpaid-only filter; payslip e-mail queued once, no
delivery claimed without a provider, and retry reusing the same message. The Playwright spec drives exports, ledger paging, the
gratuity rule and a two-person provision run, the bank file, payslip e-mail and a two-person full-and-final settlement with payment
and a refused second settlement through the screens.
