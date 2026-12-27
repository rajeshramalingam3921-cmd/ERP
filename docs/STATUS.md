# Project status

_Last updated: 2026-12-13 — Phases 1–10 delivered (Phase 10: Tally + SAP enterprise upgrades, see 7d). Not yet deployed: go-live needs the owner actions in `docs/RELEASE_CHECKLIST.md`._

## 1. Starting point (repository inspection)
The repository was **empty** (no commits, no files; the remote had no branches). There was no existing code,
database, data or configuration to preserve, so no backup was required before starting. The prescribed stack
was adopted as specified.

## 2. Phase 1 — Foundation: delivered

| Area | Delivered |
|---|---|
| Organisation | Companies (GSTIN/PAN/state, FY start month, approval setting), branches, departments, financial years with auto-generated monthly periods, period close/reopen, year close |
| Numbering | Gap-free, branch- and FY-scoped document sequences |
| Identity | Users, bootstrap admin, company-scoped roles (4 templates + custom), 16 permissions, branch-scoped grants, approval limits, last-admin protection |
| Auth | Login, rotating refresh tokens with reuse detection, logout, change password, lockout, rate limits |
| Chart of accounts | Hierarchical groups/ledgers, Indian starter chart (incl. GST input/output and TDS ledgers), functional subtypes, cost/profit centres |
| General ledger | Journals with draft → submit → approve (maker-checker) → post, reject, cancel, reverse; opening-balance journals; idempotency; source references |
| Reports | Trial balance (opening/period/closing), account ledger with running balance and drill-down, profit & loss, balance sheet, dashboard; CSV export; print-to-PDF |
| Audit | Append-only audit log for all sensitive actions, viewable per record |
| Web UI | All of the above, responsive (desktop/tablet/phone), light/dark themes, keyboard-friendly forms |
| Ops | Dockerfiles, Compose stack, CI workflow, backup/restore/verify scripts |

## 3. Phase 2 — Purchase & Accounts Payable: delivered

| Area | Delivered |
|---|---|
| Supplier master | Code, legal name, GSTIN/PAN with format + checksum validation, state, payment terms (days), payable account (must be a Payable-subtype ledger), duplicate-GSTIN prevention, deactivate/reactivate |
| Purchase requisitions | Draft → submit → approve/reject (maker-checker per company setting) → closed/cancelled; branch-scoped; quantities tracked against POs |
| Purchase orders | Created standalone or from an approved requisition (cannot exceed requisitioned quantity); GST rate per line, intra/inter-state (CGST+SGST vs IGST) from branch and supplier states; approval with role approval limits; short-close when partly received; cancel releases requisition quantities |
| Goods receipts (GRN) | Against an approved PO, quantity ≤ open quantity, posting creates **Dr expense/asset / Cr GR-not-invoiced (2160)** journal with supplier party; cancel posts a reversal (blocked once invoiced) |
| Supplier invoices | PO-matched lines (against posted GRN lines) and direct expense lines; GST input credits (CGST/SGST/IGST); **three-way match** — hard stops: GRN not posted, different supplier/branch, over-invoicing; exceptions needing a second approver: rate outside tolerance %, GST rate or tax type differing from the PO; **price-variance** posting to 5210; payable credited with the supplier party |
| Duplicate bill detection | Invoice numbers normalised (case, separators, leading zeros: `INV-0042` = `inv 42`, but `1/23` ≠ `12/3`) and unique per supplier among non-cancelled invoices — enforced by a pre-check **and** a filtered unique index |
| Supplier payments | Modes: bank transfer, cheque, UPI, cash, other, allocation to open invoices (cannot exceed outstanding), unallocated amount kept as an advance; approval per company setting with role limits; **Dr payable / Cr bank** journal; cancel posts a reversal and frees allocations |
| Integrity | Posted documents cannot be edited; cancellation needs approval permission + reason and must follow dependency order (payment → invoice → GRN); row locks prevent double receipt/invoicing/payment under concurrency; idempotency keys on creates; PostgreSQL triggers reject direct-SQL edits of approved/posted purchase documents, their lines and allocations; system journals cannot be reversed through the manual-journal endpoint |
| Sub-ledger | Journal lines carry a party (supplier); payable-account lines must name a supplier, so the supplier ledger reconciles to the control account |
| Reports | Payables aging (0–30/31–60/61–90/90+, with control-account reconciliation), supplier ledger with running balance, goods received not invoiced (GRNI), PO vs receipt vs invoice variance — CSV export |
| Permissions | 9 new permissions (`suppliers.*`, `purchase.*`, `payments.*`) — 25 in total; template roles updated; existing Administrator roles back-filled by the migration |
| Web UI | Screens for all of the above, plus supplier selection on payable lines in manual journals and purchasing settings (approval switches, price tolerance) |

### Deferred from the Phase 2 module list (not built — no placeholders exist)
- ~~Supplier quotations and quotation comparison~~ — **delivered in Phase 9** (see 7c)
- ~~Purchase returns and debit notes~~ — **delivered in Phase 9** (see 7c)
- ~~Landed costs~~ — **delivered in Phase 9** (see 7c)
- TDS deduction on supplier invoices/payments (Phase 5 — GST & TDS)
- Supplier bank-detail verification, payment files for banks, and cheque printing
- Email/notification of pending purchase approvals (shown on screens only)

## 4. Phase 3 — Sales & Accounts Receivable: delivered

| Area | Delivered |
|---|---|
| Customer master | Code, legal name, GSTIN/PAN (validated; GSTIN fills state and PAN), state code (default place of supply), billing and shipping addresses, payment terms, optional **credit limit**, receivable account (must be a Receivable-subtype ledger), default salesperson, duplicate code/GSTIN prevention, credit-position view (ledger balance + open approved orders = exposure vs limit) |
| Salespersons | Master with code, contact details and active flag; assigned to customers, quotations, orders and invoices |
| Pricing | Per line: quantity × rate, **line discount %** (rounded to paise), taxable value, GST rate per line split into CGST+SGST (intra-state) or IGST (inter-state) by comparing the place of supply with the branch (or company) state; HSN/SAC per line; all amounts `numeric` |
| Quotations | Draft → sent → accepted (on conversion) / lost (with reason) / cancelled; validity date with expiry check; one live order per quotation |
| Sales orders | Standalone or from a sent quotation (same customer and branch); customer PO number; **credit check** on submit (customer row locked; exposure = receivable balance + open approved orders) — over the limit goes to approval with a credit-hold note; company switch to require approval for every order; maker-checker with role approval limits; reject; cancel, or **short-close** once anything was delivered or invoiced |
| Delivery challans | Against an approved order, **partial deliveries**; draft → dispatched (reserves the order quantity under a row lock; over-delivery refused) → delivered (date and receiver recorded); transporter, vehicle, tracking/LR number; cancelling a dispatched challan needs approval permission and a reason and is blocked once invoiced; printable challan. Since Phase 4, dispatch also issues stock and posts cost of goods sold (see below) |
| Sales invoices | Lines from dispatched challan lines, from undelivered order quantity (advance/service billing), or direct lines against an income ledger; **partial invoicing**; linked lines always take price, discount, GST and account from the order (server-enforced); credit check at posting; number assigned at posting; journal **Dr customer receivable (party) / Cr income (net of discount) / Cr output CGST/SGST/IGST**; amount in words (Indian numbering); cancellation needs approval permission + reason, is blocked by receipts or notes, posts a reversal and releases invoiced quantities |
| Tax invoice print | GST tax-invoice layout (supplier and customer GSTIN, place of supply, HSN/SAC, discount, CGST/SGST/IGST per line, HSN summary, amount in words, signatory block) printed to PDF from the browser |
| Customer receipts | Bank/cash deposit account, modes (bank transfer, cheque, UPI, cash, other), allocation to posted invoices (cannot exceed outstanding), unapplied balance kept as an advance; **Dr bank / Cr receivable (party)**; cancelling a posted receipt needs approval permission + reason and posts a reversal |
| Credit and debit notes | Against one posted invoice, per invoice line, GST at the line's rate; reasons: sales return, price adjustment, discount, deficiency, other. Credit notes always need approval by a different user; caps: credited value per line ≤ billed taxable value, returned quantity ≤ billed quantity, note total ≤ invoice outstanding (pending credit notes counted). Debit notes post directly. Journals reverse/extend the invoice entry; cancellation posts a reversal (a debit note already settled by receipts cannot be cancelled) |
| Outstanding | Invoice outstanding = total + debit notes − credit notes − posted receipt allocations |
| Integrity | Row locks in a fixed order (invoice → customer → deliveries → orders; note → invoice; receipt → invoices) prevent double delivery, double invoicing and over-allocation under concurrency; idempotency keys on creates; PostgreSQL triggers (13) reject direct-SQL edits of approved/posted sales documents, their lines, allocations and progress counters; check constraints on amounts and quantities |
| Sub-ledger | Receivable-account journal lines must name a customer (manual journals included), so the customer ledger reconciles to the control account |
| Reports | Receivables aging (not due/1–30/31–60/61–90/90+, credit limit flag, control-account reconciliation), customer ledger with running balance, **sales register** grouped by customer, salesperson or branch (credit notes negative), pending sales orders (to deliver / delivered-not-invoiced, with values) |
| Permissions | 8 new (`customers.view/manage`, `sales.view/create/approve/deliver/invoice`, `receipts.create`) — 33 in total; new template roles **Sales** and **Dispatcher**; role approval limits apply to `sales.approve`; existing Administrator roles back-filled by the migration |
| Web UI | Screens for all of the above, customer selection on receivable lines in manual journals, sales settings, dashboard tiles linking to the aging reports |

### Deferred from the Phase 3 module list (not built — no placeholders exist)
- **Configurable pricing** beyond line discounts — price lists, customer/quantity-based prices and schemes need an item master (Phase 4)
- ~~Stock movement on deliveries and sales returns~~ — delivered in Phase 4
- ~~**Refunds** of customer advances or overpaid invoices~~ — **delivered in Phase 9** (see 7c)
- **E-mailing invoices** (a server-generated invoice PDF exists since Phase 7 step 5)
- **e-Invoice (IRN/QR) and e-way bill** — Phase 5, only through an authorised provider with real credentials
- TDS deducted by customers on receipts (Phase 5)
- Email/notification of pending sales approvals (shown on screens only)
- Existing companies: the new **Sales** and **Dispatcher** template roles are created only for companies created after this migration, and existing non-Administrator template roles (Accountant, Approver, Viewer) were **not** back-filled with the new sales permissions — an administrator must add them under Users & roles

## 5. Phase 4 — Inventory: delivered

| Area | Delivered |
|---|---|
| Item master | SKU code (unique), optional barcode (unique), name, description, category, unit, type **Stock** or **Service**, HSN/SAC, GST rate, sales and purchase rates, reorder level and quantity, batch and expiry tracking, inventory / cost-of-goods-sold / income / expense ledgers (stock items default to the company's Inventory and COGS ledgers). Once an item has stock movements its type, unit, batch tracking and inventory ledger are frozen (service and database trigger) |
| Units and categories | Units of measurement with a whole-number / fractional (≤ 3 decimals) rule enforced on every stock quantity; item categories. New companies get NOS, BOX, KG, LTR, MTR |
| Warehouses | Multiple warehouses per branch (code, name, address, active flag); new companies get a `MAIN` warehouse at head office; branch-scoped users see only their branches' warehouses |
| Stock engine | One service makes every stock change. Per operation it locks the affected item/warehouse balances in a fixed order (no deadlocks; concurrent issues cannot oversell — tested), appends an immutable movement row with its **source document** (type, id, number, line), and updates balances, batches and FIFO layers. Cancellations append opposite movements; nothing is edited or deleted |
| Valuation | Company setting: **weighted average** or **FIFO**, locked once any stock has moved. Weighted average: issues take the proportional value and a full issue takes exactly the remaining value. FIFO: oldest layers first, with layer consumptions recorded so reversals restore the exact layers. All quantities `numeric(18,3)`, values `numeric(18,2)`, unit costs `numeric(18,4)` |
| Negative stock | **Never allowed.** No configuration exists to permit it (the spec allows one only when an authorised setting explicitly permits it; none was built). Every issue that would go below zero — overall or in a batch — is refused |
| Batches and expiry | Batch number (and expiry date when tracked) required on receipts of tracked items; issues name a batch or are picked **first-expiry-first-out**; expired batches are never picked for deliveries |
| Opening stock and adjustments | Stock adjustments of four kinds: **opening stock** (Dr Inventory / Cr Opening Balance 3300), **receipt** and **issue** without a purchase/sale (offset ledger chosen, default Inventory Adjustments 5110), and **physical count** (counted quantity; the difference from book stock at posting is adjusted against 5110). Draft → submit → (company setting, default on) approval by a **different user** with `inventory.approve` and role approval limits → posted. Posted adjustments are reversed (stock and journal), never deleted |
| Stock transfers | Between any two warehouses (also across branches), draft → posted → reversed; stock moves at its current cost, so no journal. Reversal is refused if the transferred stock has already been consumed |
| Purchase integration | PO lines may name an item: stock items always debit their inventory ledger and use the item's unit; non-item purchase lines may no longer debit an Inventory ledger. Posting a GRN puts stock away into the chosen warehouse at the PO rate (journal unchanged: Dr item inventory ledger / Cr GRNI); cancelling it reverses the stock, and is refused if the stock has since been issued |
| Sales integration | Quotation and order lines may name an item (description, HSN, unit, rate, GST and income ledger default from it). Dispatching a challan issues stock from its warehouse and posts **Dr COGS / Cr Inventory** at the issue cost; cancelling a dispatched challan reverses both. Stock items can only be invoiced from delivered quantities. A **sales-return credit note** returns the goods into a warehouse at their original dispatch cost (batch-wise) and adds Dr Inventory / Cr COGS to its journal |
| Reservations | Approved sales-order quantity not yet delivered is reported as **reserved**; available = on hand − reserved. (Reservations are informational: they do not block a different order's dispatch — see limitations) |
| Accounting safeguards | Manual and opening journals cannot post to Inventory ledgers (only stock documents can); every stock journal carries its source document; idempotency keys on adjustment and transfer creates; retries of submit/approve/post return the existing result instead of posting twice |
| Reports | **Stock summary & valuation** (as of a date, by warehouse/category, with a reconciliation of stock value to each inventory ledger), **movement ledger** per item with opening/closing and running balance and links to source documents, **warehouse-wise availability** (on hand by warehouse, reserved, available, on order, below-reorder flag and suggested quantity), **slow-moving / non-moving** stock over a chosen window, **batch expiry** |
| Integrity | 15 PostgreSQL triggers (migration `InventoryIntegrityGuards`): stock movements and layer consumptions are append-only; posted/cancelled adjustments and transfers and their lines are immutable; stock fields on posted GRNs, dispatched challans and posted notes cannot be changed by direct SQL; item stock fields and the company valuation method are frozen after movements. Check constraints on quantities, values and statuses |
| Permissions | 5 new (`inventory.view`, `items.manage`, `inventory.adjust`, `inventory.approve`, `inventory.transfer`) — 38 in total; the **Storekeeper** template role now manages items, adjustments and transfers, and `inventory.view` (plus `inventory.approve` for Approver) is added to the other templates for new companies; existing Administrator roles back-filled by the migration |
| Web UI | Items & warehouses (items, units, categories, warehouses), stock adjustments, stock transfers and the five reports; item pickers on PO, quotation and sales-order lines; warehouse, batch and expiry on goods receipts; warehouse and batch on delivery challans; return warehouse on sales-return credit notes; stock movements shown on every source document; valuation method and adjustment-approval switch in Company setup |

### Deferred from the Phase 4 module list (not built — no placeholders exist)
- ~~**Serial-number tracking**~~ — **delivered in Phase 9** (see 7c)
- ~~**Purchase returns**~~ — **delivered in Phase 9** (see 7c)
- ~~**Hard stock reservations**~~ — **delivered in Phase 9** (see 7c) (optional company setting)
- **Configurable negative stock** — deliberately not offered; negative stock is always refused
- ~~Unit-of-measure conversions, in-transit (two-step) transfers, landed cost~~ — **delivered in Phase 9** (see 7c). Still open: items on purchase requisitions, and re-valuation of stock for purchase price variance (variance still goes to 5210)
- Dashboard low-stock tile and barcode scanning hardware integration (CSV/Excel/PDF export of inventory reports was delivered in Phase 9)

## 6. Phase 5 — Tax and compliance (GST, TDS, e-invoice interface): delivered

**No statutory rate, threshold, section or filing format is pre-loaded.** Everything the law decides is
company configuration with effective dates (spec: "Do not hardcode assumptions that could become outdated").
The values must be entered — and verified against the law in force — by the company before relying on them.

| Area | Delivered |
|---|---|
| Registration details | Company/branch GSTIN, PAN and state code (Phase 1); per-party **GST treatment** — suppliers: registered, unregistered, composition, overseas; customers: registered (B2B), unregistered (B2C), SEZ, overseas (export) — defaulted from the GSTIN and validated against it; supplier **deductee type** (individual/HUF or other) and default TDS section. Existing parties were back-filled from their GSTIN |
| GST settings (Tax setup) | Enforce rate slabs on/off; minimum HSN/SAC digits on tax invoices (0/4/6/8); B2C-large threshold (not assumed — the outward register warns when unset); letter of undertaking number and validity; TDS rounding to rupees. Every change audited |
| GST rate slabs | Company list of allowed rates with effective-from/to dates; overlapping slabs for the same rate refused; a slab documents have used cannot be changed, only ended. When enforcement is on, quotation, order, invoice, PO and supplier-bill lines must use a rate valid on the document date |
| CGST / SGST / IGST and place of supply | Inter-state vs intra-state decided from the branch (or company) state and the place of supply; overseas customers get place of supply 96 and IGST; SEZ and export supplies are always inter-state (IGST); with a letter of undertaking valid on the document date their lines must be at 0% (zero-rated without payment), without one the rate entered is charged; only registered suppliers may charge GST that is booked as input tax (unregistered, composition and overseas suppliers are refused a non-zero rate); HSN/SAC minimum length enforced on tax invoices |
| Tax-inclusive pricing | Per sales line (quotation, order, invoice, other charges): the rate may include GST. The inclusive amount is kept exactly; tax is backed out (equal CGST/SGST halves) and any odd paisa sits in the taxable value. Credit notes follow the invoice line's mode. Purchases remain tax-exclusive |
| Input and output tax ledgers | Separate Input and Output CGST/SGST/IGST ledgers (since Phase 2/3); credit notes reverse output tax, debit notes add to it, cancellations reverse the original journal |
| Party snapshots | Each sales invoice stores the buyer GSTIN and treatment, and each supplier bill the supplier GSTIN, at the time of the document, so later master changes do not rewrite past registers |
| TDS sections | Company-defined sections (code, name, threshold rule: full amount once a threshold is crossed, or only the excess) with **rate periods** — rates for individual/HUF, others and no-PAN deductees, single-bill and yearly thresholds, each with effective dates; overlap refused; optional own TDS payable ledger |
| TDS on supplier bills | Computed on the taxable value from the rate in force on the posting date and the deductee's PAN/type; yearly threshold counts the supplier's posted bills under the same section in the financial year, with catch-up on earlier undeducted amounts when crossed; recomputed at posting under a supplier lock so concurrent bills cannot both escape the threshold. Journal: Dr expense + input GST, Cr supplier (net) and Cr TDS payable (party-tagged). Not deducting where the supplier has a section needs `purchase.approve` or `tax.manage` and a recorded reason |
| TDS deposits (challans) | Record a challan (BSR code, serial, period month, bank, amount per section) → submit → approval by a **different user** when payment approval is on → posted: Dr TDS payable / Cr bank. Pending-to-deposit per section for any month; a challan can never exceed what was deducted and not yet deposited (pending approvals reserve their amount; company-level lock). Posted challans are reversed, not deleted |
| TDS receivable | Customer receipts record TDS the customer deducted (amount and section): Dr bank + Dr TDS receivable, Cr customer for both, so the invoice is settled in full |
| Registers and reconciliation | **Outward supplies** by GSTR-1 table (B2B, B2CL, B2CS, SEZ/export with or without payment, notes to registered/unregistered), **HSN summary**, **inward supplies**, **GST reconciliation** (each of the six GST ledgers against its register for the period, with differences and net per head), **TDS payable** (deductions, deposits, by section, outstanding vs ledger) and **TDS receivable** (vs ledger). Cancellations appear as negative rows on the reversal date so registers match the ledger period by period. All with CSV export; branch filter on GST reports |
| E-invoice (IRN) and e-way bill | A provider interface for an authorised GST service; per-invoice readiness check (posted, seller/buyer GSTIN, eligible supply type, place of supply, HSN); generate/cancel IRN and e-way bill, storing only what the provider returns; every attempt logged with its outcome; cancellation order enforced (e-way bill → IRN → invoice). **No provider is included or configured**: the default refuses every call (HTTP 503) and the attempt is logged — nothing is simulated |
| Permissions | 3 new (`tax.view`, `tax.manage`, `tds.deposit`) — 41 in total. Administrator gets all three (existing Administrator roles back-filled by the migration); Accountant gets `tax.view` and `tds.deposit`; Approver and Viewer get `tax.view` — for new companies only (other existing roles are not back-filled) |
| Web UI | **Tax setup** (GST settings, rate slabs, TDS sections with rate periods), **TDS challans** (pending by month, record, submit/approve/reject/cancel), **GST & TDS reports** (six tabs, CSV, print); GST treatment, deductee type and default TDS section on parties; TDS section/waiver on supplier bills with the deduction and net payable on the bill; TDS on customer receipts; "price includes GST" on sales lines; e-invoice & e-way bill panel on posted invoices with readiness issues and the attempt log |
| Integrity | Check constraints on bill TDS (amount and base not negative, TDS not above the bill total, a section whenever TDS is deducted) and on receipt TDS (not negative); unique IRN per company; migrations `TaxConfiguration`, `TdsAccounting`, `TaxInclusivePricing`, `GstPartySnapshots`, `EInvoiceIntegration` |

### Deferred from the Phase 5 module list (not built — no placeholders exist)
- **A real e-invoice / e-way bill provider adapter.** Only the interface, the refusing default and a test double
  exist. The integration is **not operational** until an authorised provider (GSP/ASP or the official API) is
  chosen, its adapter written to the current official schema, credentials supplied through configuration (never
  source control) and end-to-end tests run against the provider's sandbox
- **Official return file formats** (GSTR-1/3B JSON, Form 26Q/24Q text files) and any portal filing; the registers
  are working aids with CSV export
- **GSTR-2A/2B matching** of input tax against supplier filings (needs portal data via a provider), ITC set-off
  order and electronic ledger balances; **TDS certificates** (Form 16A) and **TCS**
- **Reverse charge**, **lower-deduction certificates** beyond a recorded waiver, **tax-inclusive purchase pricing**,
  and e-way bills for non-invoice movements (stock transfers, deliveries before invoicing). Supplier debit notes were
  delivered in Phase 9

## 7. Phase 6 — HR, payroll and fixed assets: delivered

**No statutory rate, ceiling, slab or depreciation rate is pre-loaded.** Provident fund, ESI, professional tax,
income-tax (TDS on salary) and tax-block depreciation rates are company configuration with effective dates and
must be entered — and checked against the law in force — before use.

| Area | Delivered |
|---|---|
| Employee master | Code, name, branch, department, designation, employment type, joining date, manager; a restricted **personal group** (date of birth, gender, personal e-mail and phone, address, emergency contact, PAN, UAN, ESI number, bank name, account and IFSC) visible and editable only with `hr.personal` and never written to the audit log; PAN/UAN/ESI/IFSC format checks; designations; append-only **employment history** (joined, changed, exited with reason, reinstated); branch scoping |
| Attendance and leave | Weekly offs and the treatment of unmarked days as company settings; holidays (company-wide or per branch); leave types (paid with balances, or unpaid); append-only leave ledger (allocations, adjustments, leave taken, reversals); leave applications with approval by a second person; daily attendance marks over date ranges; monthly summaries of payable and loss-of-pay days, **frozen when the month is locked** for payroll |
| Pay components and salary structures | Company-defined earnings, deductions and employer contributions: fixed amounts, percentages of fixed earnings with **dated rates, ceilings and gross eligibility limits**, or **dated state-wise slabs**; each mapped to a ledger. Month-effective salary revisions per employee; a calculator prorates for payable days. Salary amounts need payroll permissions and stay out of the audit log |
| Payroll | Settings (salaries payable and employee advance ledgers); monthly runs calculated from locked attendance and salary structures; recalculate while draft; submit → approval by a **different user** → posted as one accrual journal per branch; salary payments (date on or after the month end) with idempotency keys; cancellation by reversal; employee **advances** (paid on approval, recovered in monthly instalments) and **reimbursement claims** (paid with the next payroll); payslips, employee pay history and a component summary report. Employees are a journal party type |
| Fixed assets | Categories with asset, accumulated depreciation, expense and gain/loss ledgers, default book method (**straight line or written-down value**), useful life/rate and residual value; **tax block rates with effective dates kept separate from the books**. Register with location, custodian and supplier; capitalisation (including assets brought in part-depreciated), branch transfers through a clearing ledger, impairment, disposal or sale with gain or loss, and prospective revision of depreciation settings — each **requested by one user and approved by another**, posting its journals once |
| Depreciation | Monthly runs that catch up missed months, one journal per branch, prepared by one user and posted by another; the latest run can be reversed while its assets have had no later transaction. Book entries are append-only |
| Reports | Asset register as at a date, depreciation and movement schedule for a period (cost and accumulated depreciation roll-forward), **tax depreciation** by block for a tax year (rolled forward year by year, posts nothing; only for users who see all branches) |
| Permissions and roles | 11 new (`hr.view`, `hr.manage`, `hr.personal`, `hr.attendance`, `hr.approve`, `payroll.view`, `payroll.manage`, `payroll.approve`, `assets.view`, `assets.manage`, `assets.approve`) — 52 in total. Administrator roles (including existing ones) get them all; new template roles **HR, Payroll, Payroll approver, Asset manager, Asset approver** for new companies |
| Web UI | **Employees** (list, profile, personal details, exit/reinstate, leave balances, salary revisions with monthly preview, payslips, history), **Leave & attendance** (applications, monthly attendance with lock/unlock, holidays and week-offs, leave types), **Payroll** (runs, pay components with rates and slabs, advances, reimbursements, summary, settings; run detail with approve/pay/cancel and payslips), **Assets** (register, categories with tax rates, approvals; asset detail with transactions, depreciation schedule, book history), **Depreciation** and **Asset reports** |
| Integrity | Database triggers keep employment history, the leave ledger and asset book entries append-only and guard payslip lines and depreciation lines of non-draft runs; locked attendance months are refused changes by the services; numeric types for all amounts; migrations `HrMasters`, `LeaveAttendance`, `SalaryStructures`, `PayrollRuns`, `FixedAssets` |

### Deferred from the Phase 6 module list (not built — no placeholders exist)
- **Statutory payroll returns and challans** (PF ECR, ESI contribution file, professional-tax returns, Form 24Q,
  Form 16) and any portal filing; **TDS on salary** is only a company-defined deduction component — no
  income-tax computation, regime choice or investment declarations
- Bonus computation and arrears for back-dated revisions. (Gratuity and leave-encashment provisions, full-and-final
  settlement, a generic bank salary-transfer file and payslip e-mail were delivered in Phase 9; bank-specific file
  formats still need each bank's specification)
- **Biometric or shift-based attendance**, overtime, and employee self-service
- **Fixed assets:** partial disposal, component accounting, revaluation, capitalisation directly from supplier
  bills or GRNs, asset verification/tagging workflows, and capital-work-in-progress

## 7a. Phase 7 — Advanced reporting and integrations: delivered

Plan (each step is built, tested and pushed before the next):
1. **Executive dashboard (MIS)** — delivered, see below
2. **Budgets and budget-versus-actual reporting** — delivered, see below
3. **Cash-flow statement and year-end closing to retained earnings** — delivered, see below
4. **Bank reconciliation (statement import and matching) and a banking/payment provider interface** — delivered, see below
5. **Excel (.xlsx) exports for tabular reports and server-generated PDF for invoices and statements** — delivered, see below
6. **In-app notifications for pending approvals and exceptions, with an e-mail channel behind a provider interface** — delivered, see below
7. **Document attachments behind a storage interface; browser tests, documentation and full verification** — delivered, see below

| Area | Delivered in step 1 |
|---|---|
| Executive dashboard | One endpoint (`reports/executive`) with date and branch filters and a comparison with the previous period of the same length. **Each section is computed by the server only when the user holds the permission of its source report**, so a user sees only what they could already open: finance (`reports.view`): net profit, income and expenses, cash and bank balances per ledger, receivables and payables control balances, monthly income/expense trend, largest expenses, recent journals; sales (`sales.view`): net sales before tax as on the sales register, top customers, receivables aging; purchases (`purchase.view`): posted supplier bills by posting date, top suppliers, payables aging; inventory (`inventory.view`): stock value from stock movements, items at or below reorder level; tax (`tax.view`): output and input GST, net GST before set-off rules, TDS payable and receivable from the ledgers; approvals: documents waiting in each queue the user may decide; branch performance (more than one branch visible, no branch filter) |
| Drill-down | Every tile and table row links to its source: P&L, sales register, aging reports, account ledger, customer/supplier ledger, stock summary and availability, GST reconciliation and TDS reports, and the approval queues |
| Web UI | The dashboard page now uses the executive endpoint and is open to every role (sections depend on permissions); the income/expense chart component also draws sales against purchases |

Not in step 1: Excel/PDF export of the dashboard (step 5). Aging is company-wide and is not shown when one
branch is selected; payroll and depreciation runs are company-wide approval queues and are counted only without a branch filter.

| Area | Delivered in step 2 |
|---|---|
| Budgets | Per financial year, for the whole company or one branch: monthly amounts on income and expense ledgers (positive, at most two decimals, months inside the year). Draft → submitted → **approved by a different user** (or returned with a reason). One budget in preparation and one approved budget per year and scope (database unique indexes). A change to an approved budget is a **new revision** that replaces it only when approved; the old one becomes superseded and is kept. Company-wide budgets need access to every branch; branch users see and prepare only their branches' budgets. Every action audited |
| Integrity | Database triggers (migration `Budgets`): lines change only while the budget is a draft; an approved budget can only become superseded; superseded budgets never change; only drafts can be deleted |
| Budget vs actual | Whole months of one year, company or branch: budget, posted ledger actual, variance, variance % and favourable/adverse per ledger, income/expense/net totals and a monthly series; unbudgeted ledgers with postings are listed with a zero budget. Without a branch filter it uses the company-wide budget, or the branches' budgets added together. CSV export, print |
| Dashboard | A budget-vs-actual card (whole months of the year containing the period end) where an approved budget applies; budgets awaiting approval appear in the approval queue |
| Permissions | 3 new (`budget.view`, `budget.manage`, `budget.approve`) — 55 in total. Administrator (existing roles back-filled) gets all; for new companies Accountant gets view+manage, Approver view+approve, Viewer view |
| Web UI | **Budgets** (list by year, new budget by scope) and the budget editor (ledger × month grid, spread a yearly amount evenly, totals, submit/approve/return/revise/discard), **Budget vs actual** report |

Not in step 2: budgets by cost centre, copying last year's actuals into a new budget, and budgets for balance-sheet items or cash flow.

| Area | Delivered in step 3 |
|---|---|
| Year-end closing | Preview per year (income and expense ledgers still carrying a balance for the year, per ledger and per branch, and every reason it cannot be posted yet). Request needs `fy.manage` and access to all branches; refused while journals dated in the year await approval or when nothing is left to close; one request awaiting approval per year (unique index). Where the company requires journal approval a **different user** with `journal.approve` approves or rejects it with a reason; otherwise it posts at once. Balances are taken again when it posts, under a per-year lock. Posting creates **one system journal per branch, dated on the last day of the year**, bringing each income and expense ledger of that branch to zero against retained earnings (or another active equity ledger chosen). A retried request with the same `Idempotency-Key`, or a repeated approval, returns the first result and posts nothing more. A later closing picks up entries posted after an earlier one |
| Reversal | `fy.manage` + `journal.reverse`, with a reason, while the year is open: every closing journal is reversed on the year-end date through the normal reversal path, and the ledgers carry their balances again |
| Year close | Closing a financial year is now refused (`fy.unclosed_profit`) while any branch's income or expense ledger still has a balance for that year |
| Reports | Profit and loss, the dashboard trend and budget actuals leave closing journals out, so they still show the year's result. The balance sheet leaves out only the closing of the year containing its date (that year's profit stays on the "current year" line) and shows earlier years' closed profit in retained earnings. The trial balance and ledgers include closing journals (post-closing view) |
| Cash flow statement | Any period up to two years, company or branch, from posted journals (closing journals excluded). **Indirect method:** net profit, then the change in every other balance-sheet ledger, by section; a ledger can carry its own section (operating, investing or financing — balance-sheet ledgers other than cash and bank only); otherwise equity is financing, fixed-asset ledgers of asset categories investing, everything else operating. **Direct method:** each journal's net effect on cash and bank ledgers grouped by the document type that posted it (bank-to-cash transfers drop out). Opening and closing balance of every cash and bank ledger, and a **reconciliation flag**: both methods must equal the change in cash and bank. CSV export, print, drill-down to ledgers |
| Chart of accounts | New `cash_flow_category` on accounts (database check: balance-sheet accounts only). New companies get 1210 investing, 1220 operating (depreciation added back), 2210 financing; migration `YearEndClosingAndCashFlow` sets the same on existing companies' ledgers whose code **and** default name still match |
| Web UI | **Year-end closing** page (preview, request/post, approve/reject, reverse with reason, history with links to the closing journals), **Cash flow** report, cash flow section on the account form |

Not in step 3: closing entries per cost centre (closing lines carry no cost centre), a cash-flow statement split by
cost centre, automatic carry-forward of the closing into the next year's opening entries (balances already carry
forward because reports read all posted history), and classification of individual manual-journal cash lines in the
direct method (they appear as one "Manual journals" line).

| Area | Delivered in step 4 |
|---|---|
| Statement import | CSV file from the bank with a column mapping chosen from the file's own rows: date (9 formats), description, reference, separate withdrawal/deposit columns or one signed amount column (`Dr`/`Cr` suffixes, brackets, Indian digit grouping), optional running balance; header and leading rows to skip. Preview before import. Rows that cannot be read are reported by row number and block the import; rows without a date (totals, footers) or with no amount are skipped and counted. Newest-first files are put in date order. With a balance column every running balance is checked; without one the opening and closing balances are entered and must agree with the lines. Statements of a ledger follow each other (start after the previous one ends, open with its closing balance); the same file cannot be imported twice (content hash). Limits: 2 MB, 5,000 lines |
| Matching | Unmatched statement and ledger lines side by side for a date range; tick lines on both sides with equal totals (one-to-one, one-to-many, many-to-many) and match them; an entry and its reversal can be matched together without a statement line. Suggestions pair lines of the same amount within 7 days, closer dates and a shared reference (cheque or UTR number in the narration) first, one-to-one; accepted together or not at all. Unmatch. Matching never changes the ledger; every match and unmatch is audited |
| Reconciliation statement | For any date: balance per books, payments not yet presented, deposits not yet credited, bank credits and debits not yet in the books, the calculated balance per bank, the balance per imported statements and the difference. An item is cleared only when every line in its match is dated on or before that date, so earlier dates reconcile too. Ledger history before the first statement enters as one opening difference that shrinks as older lines are matched. CSV export, print, links to journals |
| Integrity | Migration `BankReconciliation`: statements, statement lines and matches cannot be updated; a line can be in one match only (unique indexes); a deferred database check at commit refuses a match that does not balance, has fewer than two lines or has a line on another ledger. Only the latest statement of a ledger, with no matched lines, can be removed |
| Banking provider | `IBankingProvider` interface for statement feeds and payment instructions through an authorised bank API or aggregator. **No provider is configured**: the status endpoint and the page say so, and a fetch is refused with `banking.not_configured` (HTTP 503) — no statement or payment status is ever simulated. A configured provider's feed would be imported through the same checks as a file. Payment instructions are not sent from any screen yet |
| Permissions | 2 new (`bank.view`, `bank.reconcile`) — 57 in total. Administrator (existing roles back-filled) gets both; for new companies Accountant gets both, Approver and Viewer get view. Bank ledgers are shared by all branches, so reconciliation needs access to all branches |
| Web UI | **Bank reconciliation** (bank ledgers with book and statement balances and unmatched counts) and per ledger: **Match**, **Statements** (import with mapping and preview, list, remove latest) and **Reconciliation statement** |

Not in step 4: bank-specific statement formats (MT940, CAMT.053, OFX, Excel files), creating a journal directly from an
unmatched statement line (record it as a journal, then match), automatic matching without review, reconciliation of
cash ledgers, and an actual banking connection (needs a bank or aggregator agreement and credentials).

| Area | Delivered in step 5 |
|---|---|
| Report exports | Every report that had CSV now also downloads as **Excel (.xlsx)** and **PDF**, and six reports gained all three: trial balance, ledger, profit and loss, balance sheet, cash flow, budget vs actual, bank reconciliation statement, the six GST/TDS registers, **receivables aging, payables aging, sales register, stock valuation, fixed asset register and payroll summary**. One `format` parameter (`csv`, `xlsx`, `pdf`) on the existing report endpoint; the three files are built from the same rows, so they agree with each other and with the screen. Excel cells are typed (amounts and quantities as numbers with `#,##0.00`, dates as dates), with a title, frozen header and filter. PDFs repeat the header row on every page, number pages and use landscape for wide reports. Same permission, branch and company checks as the report itself (an export never returns data the report would not) |
| Tax invoice PDF | `sales-invoices/{id}/pdf`: seller with branch GSTIN and PAN, bill-to and ship-to with buyer GSTIN, place of supply, intra- or inter-state, lines with HSN/SAC, quantity, rate, discount, taxable value, GST rate and CGST/SGST or IGST, totals, amount in words, HSN-wise tax summary, IRN/acknowledgement and e-way bill number when present, signatory block. Drafts and invoices awaiting approval are titled "Draft — not a tax invoice"; cancelled invoices are marked CANCELLED |
| Payslip PDF | `payroll-runs/{id}/payslips/{employeeId}/pdf`: employee details, earnings (full-month and actual) beside deductions and advance recovery, reimbursements, net pay in figures and words, payment date, employer contributions shown separately. PAN, UAN and bank account appear only for users with `hr.personal` (masked as on screen); runs not yet approved are marked "not final" |
| Rendering | PDFsharp/MigraDoc 6.2 (MIT licence), Excel written directly as Office Open XML (no library). DejaVu Sans fonts (Bitstream Vera licence, includes the ₹ sign) are embedded in the API so output does not depend on fonts installed on the server. Amounts in PDFs use Indian digit grouping |
| Web UI | **Export CSV / Excel / PDF** on every report above; **Download PDF** on the sales invoice and in the payslip window, and a PDF button per month on the employee's payslip tab. Browser print remains available |

Not in step 5: PDFs of other documents (quotations, orders, delivery challans, purchase orders, receipts, credit/debit notes,
journals), digital signatures on PDFs, the e-invoice QR code on the invoice PDF, company logos, Excel export of the executive
dashboard, and e-mailing documents (step 6 adds the e-mail channel).

| Area | Delivered in step 6 |
|---|---|
| In-app notifications | **Approval requests** to every user who could approve the document: holds the approval permission, can access the document's branch (company-wide documents only to company-wide users) and, for journals, purchase orders, supplier bills and payments, TDS challans, sales orders and invoices, credit/debit notes and stock adjustments, has an approval limit covering the amount. The maker is never asked. Covered: journals, requisitions, purchase orders, supplier bills held for match exceptions, supplier payments, TDS challans, sales orders, invoices on credit hold, credit/debit notes, stock adjustments, budgets, year-end closings, payroll runs, leave, salary advances, reimbursement claims, asset transactions and depreciation runs to post. **Decisions** (approved, posted, rejected or returned, with the reason) go back to the person who submitted. A request is **resolved for everyone** as soon as the document stops waiting (approved, rejected or cancelled). **Low stock**: active stock items whose available quantity (on hand less open approved sales orders) is at or below the reorder level, to company-wide users with inventory access, once per item until it recovers (checked hourly). **Backups**: everyone with `company.manage` when no backup has completed in 26 hours or no restore drill has passed in 9 days, where the backup service reports to the server (checked hourly) |
| How it works | Every action already writes an audit entry in the same transaction as the change; a background worker reads new entries every 15 seconds, decides recipients from the document's current state and records each entry as processed in the same transaction as the notifications, so a notification is never created twice or lost, and the API's request path does not change. Several API instances share the work through a database lock |
| E-mail channel | `IEmailSender` interface with an SMTP implementation (any relay with STARTTLS). E-mail is **opt-in per user** and, with no provider configured (the default), **nothing is queued or sent** and the page says so. Messages go through an outbox: sent by the worker, never twice (row locks), retried after 2, 4, 8 and 16 minutes and marked failed after five attempts with the error kept; administrators see the company's sent/waiting/failed counts. Each e-mail has the title, amount and a link (when `Notifications:AppBaseUrl` is set) and how to turn e-mail off |
| API | `notifications` (own only, unread filter, paging), `notifications/summary`, mark one or all read, `notifications/settings` (e-mail opt-in, channel status) |
| Web UI | **Bell** in the top bar with the unread count and the latest five (opening one marks it read and goes to the document), **Notifications** page (unread/all, mark all read, e-mail setting and channel status) |

Not in step 6: push or SMS channels, digests, per-event preferences, budget-overrun and overdue-receivable alerts, notifications
about e-invoice failures, and real-time delivery (the bell refreshes every minute and on navigation). The SMTP sender is tested
against a local test server only; **no real mail provider has been connected or verified**.

| Area | Delivered in step 7 |
|---|---|
| Attachments | Files on journals, requisitions, purchase orders, supplier bills and payments, sales orders, sales invoices, credit/debit notes, customer receipts, stock adjustments, TDS challans and fixed assets. **Permissions follow the document**: view needs the document's view permission and access to its branch; adding and removing needs the permission that prepares that document type. Other companies cannot see or reach a file |
| Upload checks | Allowed: PDF, PNG, JPEG, XLSX, DOCX, CSV, TXT. The extension **and the file's leading bytes** must agree (a renamed executable is refused); size limit (default 10 MB, configurable) enforced while reading; file names cleaned of paths and reserved characters; content type set by the server |
| Integrity | SHA-256 stored at upload and **verified on every download** (a file altered on disk is refused). Removal needs a reason and keeps the file and row; uploads and removals are audited; a database trigger rejects deleting attachment rows or changing anything other than the one-time removal |
| Storage | `IFileStorage` interface; local-directory implementation (`Storage:LocalPath`, atomic writes, never overwrites, keys cannot escape the root). Outside Development/Testing, no path configured means attachments are **off** and the API says so (503) |
| Web UI | **Attachments** panel on the twelve document pages: list, upload with description, download, remove with reason, show removed |

Not in step 7: object storage (S3/Azure) adapters, virus scanning, previews/thumbnails, attachments on masters other than fixed
assets (suppliers, customers, employees, items), and removal of the stored file itself (removed files stay on disk for the
record). Backups of the storage directory must be arranged with the database backups (Phase 8).

### Phase 7 verification (this session, end of Phase 7)

| Check | Result |
|---|---|
| `dotnet build -warnaserror` | 0 warnings, 0 errors |
| Backend tests (`dotnet test`) on PostgreSQL 16 | **268 passed, 0 failed** (31 new for attachments: 26 unit, 5 integration) |
| `has-pending-model-changes` | No pending changes |
| `npm run lint`, `npm run typecheck`, `npm run build` | Pass |
| Playwright e2e against production-mode API + built web (`rajex_e2e_p7` database, migrations applied on start) | **17 passed, 0 failed** (the 16 earlier specs plus the new attachments spec) |
| NuGet vulnerable-package scan (incl. transitive) | None |
| `npm audit` | 0 vulnerabilities |
| Docker images / Compose stack, GitHub Actions | **Not run in Phase 7** |

## 7b. Phase 8 — Mobile, deployment and production readiness: delivered

Plan (each step is built, tested and pushed before the next):
1. **Backup and restore verification** — delivered, see below
2. **Monitoring and recovery: readiness checks, metrics, runbook** — delivered, see below
3. **Deployment automation: staging/production configuration, deploy with pre-deploy backup, health check and rollback, CI** — delivered, see below
4. **API support for mobile clients: native sign-in and device sessions** — delivered, see below
5. **Flutter app: sign-in, dashboard, approvals, notifications, attachments** — delivered, see below
6. **Mobile security and testing** — delivered, see below
7. **Production release checklist and final verification** — delivered, see below and `docs/RELEASE_CHECKLIST.md`

| Area | Delivered in step 1 |
|---|---|
| Backup set | `backup.sh` writes the database dump, an archive of the attachment folder, a manifest and `SHA256SUMS`. The manifest (row counts of all tables, posted-ledger totals per company, every trigger, last migration) is read in the **same snapshot** as the dump. Optional retention removes only this database's old sets |
| Restore | `restore.sh` restores into a new database and an empty folder only; checksums verified first; bare `.dump` files from older backups still accepted |
| Verification | `verify-restore.sh`: balanced posted journals, journal totals, ledger balance per company, stock balances equal to the stock ledger, core triggers, attachment files present and matching SHA-256, and against the manifest: row counts, ledger totals, the full trigger list, last migration |
| Drill | `backup-drill.sh`: backup → restore into a scratch database and folder → verify → remove the scratch copy (`--keep` to inspect) |
| Tests | `scripts/tests/backup-scripts-test.sh` (28 checks): the drill passes; restore refuses an existing database, a non-empty folder, a missing folder, an invalid name, a damaged dump and an edited manifest; verify catches an altered file, a missing file, an extra row, an unbalanced ledger and a dropped trigger; a backup taken **during concurrent writes** matches its manifest exactly; retention removes only the right directories. Added to CI after the browser tests (CI now also gives the API a storage folder) |

Verified here: the test passed 28/28 against the Phase 7 browser-test database (103 tables, 60 triggers, 2 attachment files), and again
after the environment restarted. Not done in step 1: scheduling (cron/systemd timers or the hosting provider's jobs), off-site copies
and encryption of backup sets, and point-in-time recovery (WAL archiving). These depend on the hosting choice and are listed in the
release checklist.

| Area | Delivered in step 2 |
|---|---|
| Health | `/health/live` (no dependencies, so a database outage does not restart containers in a loop) and `/health/ready` with five checks: database (5 s timeout), migrations not yet applied (Unhealthy), attachment storage writable (write/read/delete probe; Degraded), notification worker heartbeat (Degraded when stalled or failing 3 times), e-mail outbox (Degraded on a failure in 24 h or a message 30 min overdue). Degraded answers 200 and names the impaired part; Unhealthy answers 503. Descriptions are fixed texts; error details go only to the log. `/health` kept for existing probes |
| Metrics | `/metrics` in Prometheus text format, only with `Monitoring__MetricsToken` (constant-time comparison; 404 when unset, 401 on a wrong token): requests by method and status class, latency histogram, uptime, memory, thread-pool queue, worker heartbeat and failures, notification backlog, e-mail outbox, storage and database status |
| Logging | One line per request with the route template (no ids or query strings), status and duration in the correlation scope; slow requests as warnings; `Logging__Format=json` for one JSON object per line. Server-error messages in the web app now show the correlation id as "Reference: …" |
| Recovery | An API started while the database is down now starts and reports not-ready instead of exiting (first-administrator setup touches the database only when configured). `docs/RUNBOOK.md`: meaning of every check and metric, suggested alert rules, and procedures for database outage, pending migrations, storage, stalled worker, e-mail failures, restore from backup, deployment rollback, lockouts and key rotation |
| Tests | 6 new (live/ready, broken and unconfigured storage without leaking details, unreachable database → 503 while live stays 200, stalled and failing worker, failed e-mail, metrics token and content, storage probe cleanup). Checked by hand on the published API: readiness all Healthy with the worker running, metrics 401 without the token, JSON log lines with correlation ids and no secrets |

Not in step 2: an alerting system or dashboards (Prometheus/Grafana, an uptime service) — the endpoints and suggested rules are
ready for whichever the hosting provides; distributed tracing; log shipping.

| Area | Delivered in step 3 |
|---|---|
| Stack | `deploy/compose.yml`: Caddy TLS proxy (automatic certificates, HSTS) → web → api → PostgreSQL 16, plus a backup sidecar (nightly backup set, weekly restore drill, health check on backup age). Per-environment files `deploy/env/{staging,production}.env.example`; real env files and deploy state are git-ignored |
| Hardening | Read-only root filesystems, all capabilities dropped, `no-new-privileges`, non-root users, only the proxy publishes ports, rotated JSON logs, health checks on every service, attachment volume owned by the API user |
| Deploy | `scripts/build-images.sh <tag>` (git commit recorded; optional registry push; optional build-only CA for proxied networks) and `scripts/deploy.sh <env> <tag>`: preflight (refuses `change-me` values, short secrets, `internal` TLS in production, missing images) → pre-deployment backup set → migrations by a one-shot `--migrate-only` container → start and wait for health → smoke test through TLS → **automatic rollback** to the previous version on failure, with the backup set named |
| API changes | `--migrate-only` mode; `X-Forwarded-*` trusted only from configured networks/proxies (previously from any sender, which let clients spoof the IP used for rate limits and the audit log); configurable rate limits in the stack |
| Fix found by testing in containers | A page reload that interrupted a token refresh, or two tabs refreshing at once, was treated as token theft and signed the user out. A token replaced by rotation less than 30 s ago (`Jwt__RefreshReuseGraceSeconds`) may now refresh once more, only while its session is still active (not after logout, revocation or detected reuse). 2 new tests; the replay-after-window test now ages the token explicitly |
| Tests | `scripts/tests/deploy-test.sh` (29 checks: refusals, first deployment, sign-in and data through TLS, upgrade with backup, broken release rolled back with data intact, drill inside the stack, hardening). The **full browser suite (17) passed against the containerised stack over HTTPS**. Added to CI as a `deploy` job. Backend tests: 276 passed |

Not in step 3: deployment to real servers (needs your hosting, DNS and approval), a secret manager, a container registry,
high availability, managed PostgreSQL with point-in-time recovery, zero-downtime upgrades. See `docs/DEPLOYMENT.md` §6.

| Area | Delivered in step 4 |
|---|---|
| Sessions | Every sign-in is now a **session** (browser or device) holding its refresh-token family: device name (from the app, or e.g. "Chrome on Windows" from the browser), platform, app version, created, last active, last address, absolute end (30 days for browsers, 90 for the app). Access tokens carry the session id and **stop working within 10 s of the session ending** (at once on the instance that ended it) instead of running to their 15-minute expiry |
| Mobile sign-in | `POST /auth/mobile/login` with a device description (installation id, name, platform android/ios, version) and `POST /auth/mobile/refresh`: tokens in the body only, no cookie; 30-day refresh tokens rotating on every use, with the existing reuse detection and grace window. Signing in again on the same installation replaces its session (unique index) |
| Devices | Users list their sessions and end one, or all others; administrators with `users.view`/`users.manage` see a member's sessions and sign them out everywhere. Logout ends that session only; password change, access removal, detected token reuse and an administrator's sign-out end sessions with their tokens. At most 20 live sessions per user (least recently used ends). All audited |
| App versions | `Mobile__MinimumAppVersion`: older apps get `426 app.update_required` at sign-in and refresh; `GET /api/v1/mobile/config` tells the app the minimum before it signs in. Browsers are not affected |
| Upgrade | Migration `DeviceSessions` turns every existing refresh-token family into a session (checked on copies of the Phase 5 and Phase 7 test databases: 214 of 214 live sign-ins kept, ended ones recorded as ended, every token linked). Access tokens issued before the upgrade are refused once; the web app refreshes silently |
| Web UI | **Account** page (from the user name in the top bar, or "Account & devices"): signed-in devices with "sign out device", "sign out all other devices", and change password. **Users → Devices**: a member's sessions and "Sign out of all devices" |
| Tests | 17 new backend tests (mobile sign-in, validation, revocation stopping access tokens, replacement per installation, sign-out of others, logout vs password change, absolute session end, minimum version, session limit, administrator view and permissions, browser names); the removed-user test now expects the old token to fail at once. 2 new browser tests. API guide for the app: `docs/MOBILE_API.md` |

Not in step 4: push notifications (need a provider such as Firebase Cloud Messaging and its credentials; the app polls
notifications until then), sign-in with biometrics (an app-side unlock of the stored token, step 6), and single sign-on.

| Area | Delivered in step 5 |
|---|---|
| Approval inbox (API) | `GET/POST /companies/{id}/approvals…`: one list of the documents of 15 kinds the user may decide (journals, requisitions, purchase orders, supplier invoices and payments, TDS challans, sales orders and invoices, credit/debit notes, stock adjustments, leave, advances, claims, asset transactions, payroll), a summary of each with its lines, and approve/reject. Every decision is passed to the existing service of that document, so no rule is duplicated or weakened; reject always needs a reason. Budgets, depreciation and year-end closing are counted but decided in the web app |
| Flutter app (`mobile/`) | Android and iOS project. Sign-in with the device's installation id, model and app version; refresh token in the platform's secure storage (Keychain "this device only", Android Keystore-backed), access token in memory only; one shared refresh when several requests expire together; session ended elsewhere → back to sign-in with a message; `426` → "Update required" screen. Company choice (automatic with one). **Dashboard**: this month or financial year to date (from the company's FY start) — cash and bank, receivables, payables, income, expenses, profit vs the previous period, sales, purchases, stock value, pending approvals. **Approvals**: inbox, document summary with lines and attachments, approve (optional note) and reject (reason required), the server's refusal shown as sent. **Notifications**: list, unread badge, mark read / all read, open the approval a notification points to. **Attachments**: open (download to the app's temporary folder) and add (same extensions and size limit as the server). **Devices**: list and sign out a device |
| Configuration | API address fixed at build time (`--dart-define=RAJEX_API_URL=https://…`); the app refuses `http` except to a loopback/emulator address in debug builds. Android release: HTTPS only, no app-data backup |
| Tests | 6 backend tests (inbox contents and details, maker-checker refusal and single posting on a repeated approval, reject reason, visibility and permissions, every kind's query, HR decisions with notes). 21 Flutter tests (`flutter test`): API client (sign-in, token refresh and rotation, single refresh for parallel requests, session ended, update required, error and validation messages with references, downloads and uploads), models, and screen flows (sign-in and sign-out, company choice, reject needs a reason and is sent once, approval refused by the server, notification → approval, session ended, update required). CI job `mobile`: analyze + test |

Not verified in step 5: the app has **not been built or run on an Android or iOS device or emulator** here — the Android SDK
download is blocked by this environment's network policy and iOS builds need macOS with Xcode. Screens were tested with
Flutter's widget tests against a scripted server, not against the running API. Not built: push notifications, biometric
unlock and screen-capture protection (step 6), offline use, creating documents from the phone, store listings and release
signing (need your developer accounts and signing keys).

| Area | Delivered in step 6 |
|---|---|
| App lock | Fingerprint, face or device screen lock (PIN/pattern/password accepted, so a failed fingerprint never locks the user out). On by default where the phone has a screen lock; asks at start with a stored session, after the chosen time away (immediately, 1, 5 … minutes) and after that time without a touch while open. Turning it off needs the device authentication. The system prompt pausing the app does not lock it again; a first start without a session never asks. Lock screen keeps the app's state underneath (not visible, not touchable) and offers sign-out |
| Server policy | `Mobile__RequireAppLock` (users cannot turn the lock off; phones without a screen lock cannot open the app), `Mobile__AppLockMinutes` (maximum, 1–60, default 5), `Mobile__AllowScreenshots` (default off), published in `GET /mobile/config` and cached for offline starts. In the deployment env files (production example: lock required) |
| Screen protection | Android `FLAG_SECURE` from the first frame (screenshots, recording, app-switcher preview) unless allowed; both platforms show a cover instead of figures when the app leaves the foreground |
| Security review fixes | Redirects are no longer followed (one could have forwarded the bearer or refresh token), and a redirect answer is an error instead of an empty success; error bodies of an unexpected shape no longer break error handling; opened attachments are deleted at sign-out, session end and start; statuses shown as words ("Pending approval") |
| Live tests | `mobile/test/live` (11): the app's own API code against the running API — policy before sign-in, device sign-in, wrong password message, company/user setup, inbox and details, attachment uploaded in the office and opened on the phone, maker-checker refusal with the server's message, reject needs a reason (a rejected journal returns to Draft with its reason), approval posts once on retry (trial balance checked), dashboard figures, notification reaches the approver and is marked read, administrator sign-out ends the app's session within seconds, outdated app asked to update. **Passed 11/11 here** against the published API on a fresh database; added to the CI e2e job |
| Tests | Flutter: 42 (was 21): lock rules with a controlled clock, lock and blocked screens, app-switcher cover, security settings, policy from the server and offline, redirects against a real local HTTP server, error parsing, file clean-up. Backend: 1 new (policy settings and the 60-minute cap) plus the config defaults |

Found by the live tests (the scripted server had it wrong): the request notification is created only while the document is
still waiting when the worker runs, and a rejected journal goes back to Draft. Neither was a server defect.

Not verified in step 6: the app still has **not been built or run on a device** (Android SDK download blocked here; iOS
needs macOS), so the native parts — `FlutterFragmentActivity`, `FLAG_SECURE`, the AppCompat themes and the biometric prompt —
are written to the plugins' instructions but unproven; checking them on real Android and iOS phones is in the release
checklist. Not built: certificate pinning (by decision, see `mobile/README.md`), root/jailbreak detection, push
notifications.

| Area | Delivered in step 7 |
|---|---|
| Release checklist | `docs/RELEASE_CHECKLIST.md`: what was verified here (with results), and the owner's go-live items — CI and merge, hosting/DNS/secrets, staging with device tests of the app, tax/payroll/depreciation review, integrations, operations, store release — plus the go-live day and first-week steps |
| CI on GitHub was failing (now fixed) | The e2e job failed on GitHub for several pushes: (1) `ubuntu-latest` became 26.04 without `postgresql-client-16` (backup drill step) — the job is pinned to 24.04; (2) the browser suite, one administrator on one machine, ran into the rate limits (600 requests/min per user) ("Too many requests", seen as intermittent sales/accounting failures; reproduced here) — the test stack raises its limits, production keeps the defaults; (3) the log step on failure used a `tail` form the new runner rejects — fixed (also in the deployment test), and failure screenshots and logs are now uploaded |
| Checked for production | Through Caddy → web → API the API sees the real client address (rate limits, audit, sessions are per user, not per proxy). Git history scanned for secrets: none |

### Phase 8 verification (this session, end of Phase 8)
All on the final code, on a separate development PostgreSQL 16 with fresh databases dropped afterwards:
backend 300 passed (build with warnings as errors clean, no vulnerable NuGet packages); web lint, type check and build
clean, npm audit 0; browser suite 19 passed on an empty database; Flutter analyze clean, 42 tests passed, live API tests
11 passed; backup/restore drill 28 passed; deployment test in containers 29 passed (images built from this branch).
On GitHub, the run of the previous commit had backend, frontend, mobile, deploy green and the browser suite and the
mobile live tests passing in the e2e job (it then failed at the backup-drill package install, fixed here). With the
fixes, GitHub run 48350087409 on `9c424ad` passed all five jobs (backend, frontend, mobile, e2e, deploy).

## 7c. Phase 9 — Deferred features: delivered

Built by four parallel work streams and merged; each stream's full rules, decisions and limitations are in
`docs/phase9/`. No new permissions were needed: every feature reuses the existing purchase, payment, receipt,
sales, inventory, payroll, HR and user-management permissions, so the backend checks are the same ones the
existing screens rely on.

| Area | Delivered | Details |
|---|---|---|
| Supplier debit notes / purchase returns | Against a posted bill, per line; stock leaves at the cost it came in (receipt's FIFO layer first, batches honoured); input GST and the bill's TDS reversed proportionally; refused once that TDS is deposited; approval, idempotent create, cancel by reversal. Order units (e.g. boxes) are converted to the stock unit, and serial-tracked items must name the serials going back (they leave stock and return on cancellation) | `docs/phase9/accounting.md` |
| Contra vouchers | Cash deposit / withdrawal, bank and cash transfers between cash/bank ledgers only; own series; payment approval; reversal; shown in bank reconciliation | `docs/phase9/accounting.md` |
| Customer refunds | From an unapplied receipt or a credit note; capped by the source's remaining balance and the customer's credit balance under row locks; reversal | `docs/phase9/accounting.md` |
| Supplier quotations | Recorded against an approved requisition; comparison with the lowest rate per line and lowest complete total; winner becomes a draft PO (normal PO approval) | `docs/phase9/accounting.md` |
| Password reset by e-mail | Same answer whether or not the account exists; single-use hashed token (30 min default); rate limits; through the e-mail outbox (stays queued without SMTP); reset ends every session | `docs/phase9/security.md` |
| Two-factor sign-in | TOTP (RFC 6238) with recovery codes, locally generated QR, secret encrypted with Data Protection; two-step sign-in on web and mobile; lockout after wrong codes; administrator reset; optional company requirement enforced on the backend. Also fixed a refresh-token race that could end a session on reload | `docs/phase9/security.md` |
| Alternate units | Up to 20 per item with a factor to the stock unit; orders and invoices can use them; stock always kept and valued in the stock unit | `docs/phase9/inventory.md` |
| Two-step transfers | Dispatch to Goods in Transit (1145), full or partial receipt, shortage write-off by an approver, in-transit report reconciled to the ledger | `docs/phase9/inventory.md` |
| Serial numbers | One serial per unit on receipt, picked on every issue, unique per item, serial history | `docs/phase9/inventory.md` |
| Hard reservations | Optional company setting: approved orders reserve stock; other orders' dispatches cannot use it | `docs/phase9/inventory.md` |
| Landed cost | Charges apportioned over GRN lines by value or quantity; on-hand share capitalised, issued share to COGS; reversal while stock is unmoved | `docs/phase9/inventory.md` |
| Report exports and ledger paging | CSV/Excel/PDF for the eleven print-only reports; account ledger paged with brought-forward balances | `docs/phase9/reports-hr.md` |
| Gratuity and leave-encashment provisions | Company-entered rules (nothing hard-coded), maker-checker runs posting the change in liability; marked as needing professional review | `docs/phase9/reports-hr.md` |
| Full-and-final settlement | Last salary days, encashment, gratuity, advance recovery; approval, posting, payment, printable statement; once per exit | `docs/phase9/reports-hr.md` |
| Bank salary file and payslip e-mail | Generic CSV (bank-specific formats need the bank's specification); payslips queued once per employee through the outbox, never shown as sent without SMTP | `docs/phase9/reports-hr.md` |

Database: migrations `P9Inventory`, `P9Security`, `P9Accounting`, `P9ReportsHr` and `P9Integration` (serials on
debit-note lines). They create new tables and columns, add integrity triggers, and add the Goods in Transit (1145) and
Landed Cost Clearing (1146) ledgers to existing companies; they do not change or delete existing data. Take a
backup before applying them in production, as for every release.

### Phase 9 verification (this session, after merging all four work streams)

| Check | Result |
|---|---|
| `dotnet build -warnaserror` | 0 warnings, 0 errors |
| Backend tests (PostgreSQL) | **363 passed**, 0 failed (300 before Phase 9) |
| Web: lint, `tsc --noEmit`, production build | clean |
| Browser tests (Playwright, fresh database, CI settings) | **29 passed**, 1 skipped (the e-mail round trip of a password reset, which needs an SMTP sink; it passed when run with one) |
| Flutter `analyze` / `test` | no issues / 45 passed, 12 live tests skipped |
| Flutter live tests against the running API | 12 passed (including two-step sign-in with a real code) |
| Migration model check (`has-pending-model-changes`) | no pending changes |

Still not built (and why): real e-invoice / e-way bill provider and portal filings (need an authorised provider and
credentials); statutory payroll returns; bank-specific salary file formats; two-factor setup inside the mobile app;
SMS or passkey factors; requesting quotations from suppliers; splitting an award across suppliers; serial-level costing.

## 7d. Phase 10 — Tally & SAP enterprise upgrades: delivered

Delivered end-to-end across Track C (hardening & polish), Track A (Tally Power Pack), and Track B (SAP Core Pack) with
one cohesive migration (`Phase10TallySap`) that backfills three system ledgers for existing companies — **1148 Work in
Progress (Manufacturing)**, **2135 TCS Payable**, and **4310 Foreign Exchange Gain / Loss** — updates the
`ck_sales_invoices_total` check constraint for TCS, and adds an append-only PostgreSQL trigger on
`document_approval_records`.

| Area | Delivered |
|---|---|
| Hardening & attachments | Server-side COGS masking on Delivery & Customer Note API responses when the caller lacks `inventory.view`; attachments expanded to Phase 9 & 10 documents (`SupplierDebitNote`, `SupplierQuotation`, `ContraVoucher`, `CustomerRefund`, `LandedCostVoucher`, `Quotation`, `Delivery`, `GoodsReceipt`, `ProductionOrder`) with UI panels added; `README.md` updated |
| Tally keyboard UX | Global **Go To (`Alt+G` / `Ctrl+K`)** fuzzy command palette across all permitted screens & quick vouchers, plus Tally voucher hotkeys (`F4` Contra, `F5` Payment, `F6` Receipt, `F7` Journal, `F8` Sales Invoice, `F9` Supplier Invoice, `?` shortcut help) |
| Server-side document PDFs | MigraDoc/PDFsharp server-generated PDFs (`GET …/{id}/pdf`) + **Download PDF** buttons for Quotations, Sales Orders, Delivery Challans, Purchase Orders, Customer Receipts, Supplier Payments, and Customer Credit/Debit Notes (in addition to Tax Invoice with TCS and Payslip) |
| Tally Price Lists | Named Sales/Purchase price lists with effective validity dates, quantity tiers (`MinQuantity`, `Rate`, `DiscountPercent`), customer assignment, and live price resolver (`/price-lists/resolve`) + UI (`/price-lists`) |
| Tally/Excel Bulk CSV Import | CSV template download, dry-run row-by-row validation preview, and atomic transaction commit for **Items, Customers, Suppliers, and Chart of Accounts** delegating through existing domain services + UI (`/import`) |
| GST Returns, 2B, RCM & TCS | **Reverse Charge (RCM)** on supplier invoices (self-assessed Dr Input GST / Cr Output GST; excluded from supplier payable); **TCS** on sales invoices (Cr `2135` TCS Payable); **GSTR-1 JSON** export; **GSTR-3B** working summary (Tables 3.1a–d & 4A, JSON/CSV/Excel/PDF); **GSTR-2B reconciliation** matching portal CSV/JSON against posted bills with at-risk ITC calculation + UI (`/reports/gst-compliance`) |
| SAP Controlling (CO) | **Cost Centre & Profit Centre P&L** report reconciled to main P&L (excluding year-end closing journals) with CSV/Excel/PDF export + UI (`/reports/cost-centres`) |
| SAP Multi-Currency & Forex | Foreign currency master, dated exchange rates, rate resolver, optional currency/rate on sales & supplier invoices, and realized **Forex Gain/Loss** posting against `4310` + UI (`/currencies`) |
| SAP Manufacturing (PP) & MRP | **Bills of Materials (BOM)** with scrap % & standard overhead; **Production / Work Orders** (`Draft → Released → InProgress → Completed / Cancelled`) issuing raw materials via `StockEngine` into **1148 WIP** (`Dr 1148 / Cr Inventory`) and receiving finished goods at actual material + absorbed overhead cost (`Dr FG Inventory / Cr 1148 + Overhead`) with full reversal on cancel; **MRP** demand explosion across open sales orders, reorder targets, BOMs and open POs/MOs + UI (`/boms`, `/production-orders`, `/mrp`) |
| SAP Warehouse Bins & Multi-Level Workflows | **Warehouse Bins** (`Zone / Aisle / Rack / Bin`, capacity, default item bin) + UI (`/warehouse-bins`); **Multi-Level Approval Workflows** by document type & amount band with sequential role enforcement and PostgreSQL append-only decision log (`trg_document_approval_records_immutable`) + UI (`/workflows`); they decide on the documents themselves since 2026-12-25 (before, only the ordinary single approval counted) |

### Phase 10 verification (this session)

| Check | Result |
|---|---|
| `dotnet ef migrations has-pending-model-changes` | No pending changes |
| `dotnet build Rajex.sln -warnaserror` | **0 warnings, 0 errors** |
| Backend tests (`dotnet test`) on PostgreSQL 16 | **369 passed, 0 failed, 0 skipped** (all 364 existing + 5 end-to-end Phase 10 integration suites) |
| Web (`npm run lint`, `npm run typecheck`, `npm run build`) | **Clean** (all 128+ routes compiled) |

## 7e. Phase 11 — Retail POS, CRM, CTS-2010 Cheque Printing & Overdue Interest: delivered

Delivered end-to-end with migration `Phase11PosCrm` (tables `crm_leads`, `crm_lead_activities`, `crm_service_tickets`):

| Area | Delivered |
|---|---|
| Retail POS (Tally POS) | Quick billing screen (`/pos`, barcode/SKU/name lookup via `GET /pos/items`, price-list resolution, on-hand stock badge, tax-inclusive toggle, tendered & change calculation). `POST /pos/checkout` atomically issues stock (`StockEngine` FIFO/WeightedAvg/FEFO + COGS journal `Dr 5100 / Cr 1140`), auto-creates/reuses `WALKIN` B2C customer when omitted, posts a GST `SalesInvoice` (included in GSTR-1/3B/Sales Register), and settles a `CustomerReceipt` into Cash/Bank in one transaction. Generates 80mm thermal PDF receipts (`GET /pos/receipt/{invoiceId}/pdf`) |
| CRM Leads, Pipeline & Service Tickets (SAP SD/CRM) | Sales Leads & Opportunity Pipeline (`/crm`, `GET/POST/PUT /crm/leads`, weighted pipeline `GET /crm/pipeline`, follow-up activity log `POST /crm/leads/{id}/activities`, one-click conversion into a real ERP Customer `POST /crm/leads/{id}/convert`), plus AMC & Warranty Service Tickets (`/service-tickets`, auto-numbered `SRV-YYYY-NNNNN`, linked to Customer/Item/Serial/Contract) |
| CTS-2010 Cheque Printing (Tally) | Indian CTS-2010 202mm × 92mm cheque leaf PDF (`GET /supplier-payments/{id}/cheque-pdf`) with A/C PAYEE crossing, DDMMYYYY spaced date, payee name, Indian-wording Rupees amount, framed figures box, and authorised signatory block + **Print Cheque** button on Supplier Payment detail |
| Overdue Bill Interest Calculation (Tally) | Bill-by-bill overdue simple interest calculator on open posted sales invoices (`GET /reports/sales/interest-calculation` with `asOf`, `annualRate`, `graceDays`, `customerId`, and CSV/Excel/PDF export via `ReportExport`) + UI (`/reports/interest-calculation`) |

### Phase 11 verification (this session)

| Check | Result |
|---|---|
| `dotnet ef migrations has-pending-model-changes` | No pending changes |
| `dotnet build Rajex.sln -warnaserror` | **0 warnings, 0 errors** |
| Backend tests (`dotnet test`) on PostgreSQL 16 | **372 passed, 0 failed, 0 skipped** (all 369 existing + 3 end-to-end Phase 11 integration suites) |
| Web (`npm run lint`, `npm run typecheck`, `npm run build`) | **Clean** (all 132+ routes compiled) |

## 7f. Phase 12 — Tally XML, Job Work (ITC-04), Project Costing, Group Consolidation, E2E & Mobile CRM/POS: delivered

Delivered end-to-end with migration `Phase12Enterprise` (tables `job_work_orders`, `job_work_issue_lines`, `job_work_receipts`, `projects`, `project_milestones`, plus system ledger backfill `1149 Stock with Job Worker`):

| Area | Delivered |
|---|---|
| Export to Tally | The books of a period for an auditor who works in Tally: two XML files (`GET …/tally-xml/export/masters?from&to` and `/export/vouchers?from&to`, permission `reports.view`) for a new, empty Tally company whose books begin on the first day of the period. Masters: the groups below Tally's own ones, every ledger with its opening balance, customers and suppliers as ledgers under Sundry Debtors and Sundry Creditors, units and items. Vouchers: every posted or reversed journal of the period; a line on receivables or payables goes to the ledger of its customer or supplier. After the import every ledger has the balance it has in the ERP (`TallyExportTests` enter both files by Tally's rules and compare). Rules kept: ledger names are unique whatever their case (the one used first keeps the name, others get their code behind it); a receipt, payment or contra entry has a cash or bank ledger, a journal has none; nothing goes under Stock-in-Hand, whose ledgers vouchers cannot use; the company is not named in the files, since Tally refuses a file for a company that is not open under that name; plain ASCII, or UTF-16 when a text needs it. Opening entries become opening balances; unclosed profit of earlier years goes to Tally's Profit & Loss A/c; year-end closings of the period stay out, since Tally carries the profit forward itself. Each voucher has its journal's id, so importing a file again replaces it, and the journal number in the narration. Not exported: item lines and stock quantities, bill-by-bill dues, cost centres, party groups. At most 50,000 vouchers per file. Tally's own backup (`.001`) cannot be written: its format is not published. The import into a real TallyPrime has not been tried yet |
| Tally XML import | Dry-run and atomic import of masters from Tally XML through the domain services + UI (`/tally-xml`) |
| Tally backup import | The backup file TallyPrime writes (`.001`, or a zip/rar with it, at most 32 MB) can be taken over into a company without posted journals (`POST …/tally-xml/backup/preview` and `/import`, state under `GET …/tally-xml/backup/import`). Taken over: ledgers, customers, suppliers, items, opening balances and every accounting voucher, as posted system journals (source `TallyImport`). Not taken over: bill-by-bill dues, stock quantities and values, cost centres, orders, GST documents. The reader proves itself against the totals Tally keeps per ledger; after posting, every ledger balance is compared with Tally's in the same transaction, and any difference undoes the whole import. The format is not published: a backup holding something the reader does not know is refused, not guessed. The user needs the manage permissions for accounts, customers, suppliers and items, and create, approve and post for journals; the import is in the audit log |
| Undo a Tally import | Takes the latest import back out of a company, as if it had not been made (`GET`/`POST …/tally-xml/backup/undo`): the imported journals and their reversals, and the accounts, customers, suppliers, units and items it created, which are read from the audit log. Records it only used stay, journal numbers start again, and a new import is possible. Refused when the company has other numbered or posted journals, when a period of the import is closed, or when any other record refers to something imported (every reference of the data model is checked, attachments included). Needs the permissions of the import and `company.manage`; the company code must be typed. This is the only way a posted journal can be deleted: the database guards allow it for journals with source `TallyImport` only, while the transaction names their company (`rajex.undo_tally_import`). The audit log keeps the import and the undo |
| Job Work / Subcontracting & GST ITC-04 | GST Section 143 job work challans (`Draft → Dispatched → PartiallyReceived → Completed`), issuing raw materials via `StockEngine` into `1149 Stock with Job Worker` (`Dr 1149 / Cr 1140`), receiving finished goods with optional processing charges (`Dr 1140 / Cr 1149 + Processing`), 1-year / 3-year statutory return deadline tracking, and GST ITC-04 register with CSV/Excel/PDF exports + UI (`/job-work`) |
| Project / Job Costing | Turnkey project master, billing milestones, and live GL Cost-Centre Profitability P&L (`ActualRevenue`, `ActualCost`, `GrossMargin`, `MarginPercent`, `BudgetVariance`) with CSV/Excel/PDF exports + UI (`/projects`) |
| Multi-Company Consolidation (SAP Group Reporting) | Cross-company Trial Balance, Profit & Loss, and Balance Sheet (`POST /api/v1/consolidation`) enforcing per-company `reports.view` access, per-company breakdown columns, optional inter-company eliminations, and Current Period Profit roll-up so consolidated Balance Sheets balance + UI (`/reports/consolidation`) |
| Browser E2E & Mobile CRM/POS | Added Playwright browser E2E suite (`frontend/e2e/p10-12-enterprise.spec.ts`) covering Tally `Alt+G`, CRM Lead→Customer conversion, Tally XML import, Projects, and Consolidation; added **CRM & POS** 4th tab to Flutter mobile app (`mobile/lib/screens/crm_pos_screen.dart` + widget tests `mobile/test/crm_pos_test.dart`) for Mobile CRM Leads, Service/AMC Tickets, and Retail POS Quick Billing |
| Go-Live v1.0.0 Preflight | Added executable `scripts/preflight-v1.sh` validating env permissions (`chmod 600`), secret entropy, placeholders, ACME TLS email, backup directory, and Docker readiness without printing secrets, and updated `docs/RELEASE_CHECKLIST.md` |

### Phase 12 verification (this session)

| Check | Result |
|---|---|
| `dotnet ef migrations has-pending-model-changes` | No pending changes (`Phase12Enterprise`) |
| `dotnet build Rajex.sln -warnaserror` | **0 warnings, 0 errors** |
| Backend tests (`dotnet test`) on PostgreSQL 16 | **375 passed, 0 failed, 0 skipped** (all 372 existing + 3 end-to-end Phase 12 integration suites) |
| Web (`npm run lint`, `npm run typecheck`, `npm run build`) | **Clean** (all 136+ routes compiled) |
| Preflight script (`bash -n` & smoke test on example env) | **Passed** |

## 8. Verification actually performed (this session, end of Phase 6)

| Check | Result |
|---|---|
| `dotnet build -warnaserror` | 0 warnings, 0 errors |
| Backend tests (`dotnet test`) on PostgreSQL 16 | **186 passed, 0 failed** (unit + integration; 39 new in Phase 6) |
| `npm run lint`, `npm run typecheck`, `npm run build` | Pass |
| Playwright e2e against production-mode API + built web (fresh `rajex_e2e_p6` database, migrations applied on start) | **12 passed** (the 11 earlier specs plus the new HR/payroll/assets spec) |
| Migrations applied (18 migrations) | Pass — fresh databases in every test run and for the e2e database |
| NuGet vulnerable-package scan (incl. transitive) | None |
| `npm audit` | 0 vulnerabilities |
| Docker images / Compose stack | **Not re-run in Phases 2–6** (last verified in Phase 1) |
| GitHub Actions workflow | **Not executed** — no run has been registered on GitHub |

Phase 6 integration tests cover employee validation, branch scoping and hiding of personal data without
`hr.personal`; append-only history; leave balances, applications and approval by another user; attendance
marking and month locking; pay component rates, ceilings and slabs; salary revisions and proration; payroll
calculation from locked attendance, second-person approval, posting per branch, idempotent payments, advances,
reimbursements and cancellation; asset capitalisation, transfer, impairment, disposal and revision with
maker-checker; depreciation runs (catch-up, straight line and WDV, reversal rules, append-only lines) and the
register, movement and tax reports. The e2e spec adds a second approver user, sets up payroll, an employee and a
salary, locks the month, prepares the payroll (the preparer cannot approve it), has the approver post it, pays it
and checks the payslip; then registers and capitalises an asset, runs and posts depreciation through the
approver, and checks the asset register and the trial balance. **Not covered by an automated browser test:**
leave applications, advances, reimbursements, asset transfers/impairment/disposal and the tax depreciation
report (API-tested only).

### Phase 5 verification (recorded at the end of Phase 5)

| Check | Result |
|---|---|
| `dotnet build -warnaserror` | 0 warnings, 0 errors |
| Backend tests (`dotnet test`) on PostgreSQL 16 | **147 passed, 0 failed** (unit + integration; 34 new in Phase 5) |
| `npm run lint`, `npm run typecheck`, `npm run build` | Pass |
| Playwright e2e against production-mode API + built web (fresh `rajex_e2e` database, migrations applied on start) | **11 passed** (4 accounting incl. mobile, 2 purchasing, 2 sales, 1 inventory, 2 tax) |
| Migrations applied (13 migrations) | Pass — fresh databases in every test run and for the e2e database |
| NuGet vulnerable-package scan (incl. transitive) | None |
| `npm audit --omit=dev` | 0 vulnerabilities |
| E-invoice / e-way bill against a real provider or sandbox | **Not done — no provider exists.** Tested only with the refusing default and an in-process test double |
| Docker images / Compose stack | **Not re-run in Phases 2–5** (last verified in Phase 1) |
| GitHub Actions workflow | **Not executed** — no run has been registered on GitHub |

Phase 5 integration tests cover: tax settings, rate slabs and TDS sections (validation, overlap, immutability of
used slabs, audit); rate enforcement, HSN length, place of supply, SEZ/export with and without LUT, and refusal
of input GST from unregistered suppliers; TDS thresholds with catch-up, no-PAN rate, waivers needing rights and a
reason, missing rates, net payable and aging on the net amount; challans limited to undeposited TDS with
maker-checker; TDS deducted by customers; tax-inclusive invoices and notes; outward/inward/HSN registers, the
GST and TDS reconciliations including cancellations; and the e-invoice lifecycle with a test double (readiness,
rejection logged, permissions, duplicate refusal, cancellation order) plus the no-provider refusal. Unit tests
cover GST rules, inclusive pricing and rounding. The e2e spec configures tax, deducts TDS on a bill, deposits it
by challan, checks the GST and TDS reconciliations and CSV export, posts a tax-inclusive invoice and shows the
e-invoice request being refused and logged. The purchasing e2e spec now gives its supplier a GSTIN (input GST
is only allowed from registered suppliers). **Not covered by an automated test:** TDS section-specific payable
ledgers, the LUT-expiry path in the UI, and e-way bill generation through the UI (API-tested with the double).

### Phase 4 verification (recorded at the end of Phase 4)

| Check | Result |
|---|---|
| `dotnet build -warnaserror` | 0 warnings, 0 errors |
| Backend tests (`dotnet test`) on PostgreSQL 16 | **113 passed, 0 failed** (unit + integration; 12 new) |
| `npm run lint`, `npm run typecheck`, `npm run build` | Pass |
| Playwright e2e against production-mode API + built web | **9 passed** (4 accounting incl. mobile, 2 purchasing, 2 sales, 1 inventory) |
| Migrations applied (8 migrations) | Pass — fresh databases in every test run; the two inventory migrations applied to the existing dev and e2e databases without data loss |
| NuGet vulnerable-package scan (incl. transitive) | None |
| `npm audit --omit=dev` | 0 vulnerabilities |
| Docker images / Compose stack | **Not re-run in Phases 2–4** (last verified in Phase 1) |
| GitHub Actions workflow | **Not executed** — no run has been registered on GitHub |

Phase 4 integration tests cover: purchase-to-sale under weighted average (GRN → dispatch with COGS → sales
return at dispatch cost) with stock value reconciled to the inventory ledger after every step; FIFO layer
consumption, cancellation restoring layers, and a physical count posting the difference; maker-checker on
adjustments, permissions, database guards, idempotent creation and the item-field lock after movements;
concurrent issues of the same stock (one succeeds, no negative balance); batches with FEFO picking, transfers,
expired-batch exclusion, availability and slow-moving reports; GRN cancellation reversing stock and direct-SQL
edits of movements being rejected. Unit tests cover weighted-average and FIFO issue values and rounding,
balance coherence, FEFO ordering and unit-fraction rules. The e2e spec drives item and warehouse setup,
opening stock, a transfer, the valuation reconciliation, a stock sale through order and challan dispatch,
the movement ledger, a physical count, the negative-stock refusal, availability by warehouse and the
valuation-method lock. **Not covered by an automated test:** role approval limits on `inventory.approve` (same
mechanism as journals/purchasing), cross-branch transfers, and the batch-expiry report page beyond rendering logic.

### Phase 3 verification (recorded at the end of Phase 3)

| Check | Result |
|---|---|
| `dotnet build -warnaserror` | 0 warnings, 0 errors |
| Backend tests (`dotnet test`) on PostgreSQL 16 | **101 passed, 0 failed** (unit + integration) |
| `npm run lint`, `npm run typecheck`, `npm run build` | Pass |
| Playwright e2e against production-mode API + built web | **8 passed** (4 accounting incl. mobile, 2 purchasing, 2 sales) |
| Migrations applied (6 migrations) | Pass — fresh databases in every test run; the two sales migrations applied to the existing dev and e2e databases without data loss |
| NuGet vulnerable-package scan (incl. transitive) | None |
| `npm audit --omit=dev` | 0 vulnerabilities |

Phase 3 integration tests cover: the full quotation → order → partial delivery → partial invoicing → receipt
cycle with journal balances, invoice outstanding and report reconciliation (aging = receivable control balance,
customer ledger, register totals by salesperson, pending orders, credit position); a sales-return credit note
approved by a second user and a debit note posted directly; over-delivery, over-invoicing, over-allocation and
over-return being refused; credit-limit holds on orders and invoices (approve, reject) and the company switch
requiring approval of every order; inter-state IGST; cancellation dependency order and reversals back to zero
balances; concurrent invoicing, concurrent receipt posting and concurrent credit checks not double-counting;
RBAC, customer validation and direct-SQL tampering being rejected by the database. **Not covered by an
automated test:** role approval limits on `sales.approve` (the same mechanism is tested for journals and
purchasing), concurrent dispatch of two challans, and the note-exceeds-outstanding rule at the API level (it is
exercised by the e2e spec). Unit tests cover line
pricing with discounts and GST, credit-limit evaluation and amount-in-words.
The e2e spec drives quotation → order → challan (dispatch, proof of delivery) → invoice → receipt → refused
credit note on a paid invoice → debit note, then checks aging, customer ledger, sales register, pending orders
and the trial balance through the UI.

### Phase 2 verification (recorded at the end of Phase 2)

| Check | Result |
|---|---|
| `dotnet build -warnaserror` | 0 warnings, 0 errors |
| Backend tests (`dotnet test`) on PostgreSQL 16 | **82 passed, 0 failed** (unit + integration) |
| Playwright e2e | **6 passed** |
| NuGet / npm audits | Clean |

Phase 2 integration tests cover: the full PO → GRN → invoice → payment cycle with journal and report
reconciliation (aging totals = payable control balance, GRNI = 2160 balance), three-way-match hard stops and
approval of exceptions by a different user, price-variance posting, duplicate bill rejection, over-receipt and
over-invoicing, cancellation dependency order and reversals, concurrent duplicate invoicing/payment, RBAC and
company isolation on purchasing endpoints, and direct-SQL tampering of posted purchase documents being
rejected by the database. Unit tests cover invoice-number normalisation, GST splitting/rounding, rate tolerance, inter-state detection
and quantity/rate precision.

### Phase 1 verification (recorded at the end of Phase 1)

| Check | Result |
|---|---|
| `dotnet build -warnaserror` | 0 warnings, 0 errors |
| Backend tests (`dotnet test`) on PostgreSQL 16 | **53 passed, 0 failed** |
| `npm run lint`, `npm run typecheck`, `npm run build` | Pass |
| Playwright e2e against production-mode API + built web (desktop + Pixel 7) | **4 passed** |
| Migrations applied to fresh databases | Pass (every test run + e2e + Compose) |
| Docker images built; `docker compose up` (db + api + web healthy, login via proxy) | Pass |
| Backup → restore into new DB → integrity verification | Pass (row counts identical, triggers intact) |
| NuGet vulnerable-package scan | None |
| `npm audit --omit=dev` | 0 vulnerabilities (PostCSS pinned via `overrides`, see below) |
| GitHub Actions workflow | **Not executed yet** — written, but not run on GitHub |

Integration tests cover: authentication and lockout, refresh-token reuse detection, company and branch
isolation, RBAC, maker-checker, approval limits, idempotent creation under concurrency, concurrent posting,
gap-free numbering, closed-period rejection, reversals, direct-SQL tampering being rejected by the database,
audit trail, and trial balance / P&L / balance sheet / ledger / dashboard reconciliation.

## 9. Known limitations and decisions to revisit
- **Year-end closing** (Phase 7 step 3) posts per branch without cost centres. Balance sheets dated in a year whose
  profit is not yet closed still show it on the "prior years" line.
- **Exports:** CSV, Excel and PDF for the reports in 7a step 5 and, since Phase 9, for inventory movement, availability, slow-moving, batch expiry, GRNI, PO variance, supplier/customer ledgers, pending orders, asset movement and tax depreciation. Ledger downloads are read in batches and capped at 200,000 lines (CSV/Excel) and 20,000 (PDF); a longer ledger is refused with `report.too_large` and the screen says so.
- **Contra vouchers** were delivered in Phase 9. They do not check for a negative cash balance, like other cash
  and bank postings.
- **Purchase price variance** goes to a single account (5210), including on stock items: stock stays valued
  at the PO rate. Re-valuing stock still on hand by the variance is a later refinement.
- **Inventory and branches:** a cross-branch stock transfer moves value between warehouses but posts no journal,
  so branch-wise balance sheets do not split inventory by branch. Company-level totals are correct.
- **Inventory reconciliation** on the stock summary is shown only to users who see all branches and only on the
  unfiltered report (ledger balances are company-wide).
- **Reservations** are report-only unless the Phase 9 company setting "hard stock reservations" is on; then they block
  only sales dispatches (not adjustments or transfers) and are not topped up automatically when stock arrives.
- **Delivery cost visibility:** delivery and credit-note API responses include line cost values to any user with
  sales access; the web UI shows cost only to users with `inventory.view`. Hide it server-side if cost is sensitive.
- **Existing companies after the inventory migration:** they get the 5110 Inventory Adjustments account and the
  new permissions on Administrator roles, but **no units or `MAIN` warehouse** (those are seeded only for new
  companies), and their other roles are not back-filled with inventory permissions — set these up under Items &
  warehouses and Users & roles.
- **Purchase and sales reports** are computed on demand and unpaginated; large companies will need paging/filters.
- **Receivables party rule on old drafts:** manual journals still in draft from before Phase 3 that debit or credit
  the receivables account without a customer are now refused at submit/post until a customer is chosen on
  those lines. Already-posted journals are unaffected, but their receivable amounts have no customer, so the
  aging report shows a reconciliation difference for them.
- **Sales reports:** the sales register and receivables aging export to CSV/Excel/PDF; the customer ledger and pending-orders report are print only.
- **Invoice picker lists** load at most 200 open orders/challans/invoices per customer; very active customers will need search and paging there.
- **Notifications:** approval requests, decisions, low stock and stopped backups in the app; e-mail only once an SMTP relay is configured (none is). Recipients are worked out when the event is processed: a user who gains approval rights later is not told about documents already waiting (the dashboard queues still show them), and a notification stays visible to a user who later loses the permission (opening the document is still checked).
- **Large ledgers:** the account ledger is paged since Phase 9 (brought-forward balance per page); pages can shift
  if entries are posted between two page requests.
- **PostCSS override:** Next.js 15 bundles a PostCSS with published advisories; we pin `postcss@^8.5.34`
  through npm `overrides` instead of a breaking upgrade to Next 16. Revisit when upgrading Next.js.
- **Forwarded headers:** trusted only from `ForwardedHeaders__KnownNetworks`/`KnownProxies` (the stack's private
  network in `deploy/compose.yml`, Docker's private ranges in the root `docker-compose.yml`). Behind another proxy, set
  these to it, or rate limits and audit addresses will name the proxy instead of the user.
- **Password reset by e-mail** and **two-factor sign-in** (authenticator app) were delivered in Phase 9. Reset e-mails
  stay queued until an SMTP relay is configured. Two-factor secrets need persistent Data Protection keys
  (`DataProtection__KeysPath`); losing them means an administrator reset for every user with two-factor.
- **Tax rules must be verified before use.** Rates, thresholds, sections, the B2CL limit and HSN length are entered
  by the company; the software does not know or check current law.
- **TDS details:** the yearly threshold counts only bills under the same section; TDS is on the taxable value
  (GST excluded); if a bill is cancelled after its TDS was deposited, the section's pending amount goes negative
  (shown with a warning) until it is used against later deductions; lower-deduction certificates are handled only
  as a recorded waiver.
- **Registers are not filings.** The outward register follows GSTR-1 table names but is not the official file
  format; the GST summary shows net tax per head before ITC set-off rules.
- **Snapshots for old documents** (buyer/supplier GSTIN on invoices posted before Phase 5) were back-filled from the
  party master at migration time, so a GSTIN changed before then is not reflected historically.
- **Inclusive pricing with a discount** reports the discount ex-tax, rounded separately; a credit note on such a line
  can differ from the original line by a paisa.
- **E-invoice data limits:** document numbers such as `SI/HO/2026-27/000001` (20 characters) may exceed the portal's
  field limits; the provider adapter must validate against the current schema (or numbering must change). Recovering an
  IRN the portal already issued for a document (after a timeout) is the adapter's job; the portal's own time limits on
  cancellation and the e-way bill value threshold are not checked here.
- **Existing companies after the tax migrations** get the new permissions on Administrator only; grant `tax.view` /
  `tds.deposit` to other roles under Users & roles. TDS ledgers 1170/2130 were marked as TDS receivable/payable.

- **Payroll and asset rules must be verified before use.** PF/ESI/professional-tax rates, ceilings and slabs,
  salary TDS and tax-block depreciation rates are entered by the company; the software does not know current law.
- **Tax depreciation report is simplified** (block WDV roll-forward with a half-rate rule for additions used for a
  short period, sale proceeds deducted); it needs review by a tax professional before use in a return.
- **Assets brought in part-depreciated:** the opening accumulated depreciation is journalised on the
  capitalisation date, not as an opening-balance entry.
- **Existing companies after the Phase 6 migrations** get the new permissions on Administrator only; the new
  template roles exist only in new companies — create equivalent roles under Users & roles.
- **Payroll payment date** must be on or after the last day of the payroll month; mid-month advances are paid
  through the advances workflow instead.

## 10. Remaining phases
7. Advanced reporting and integrations — **delivered** (see 7a)
8. Mobile, deployment and production readiness — **delivered** (see 7b)
9. Deferred features (accounting gaps, sign-in security, inventory extras, reports and HR) — **delivered** (see 7c)

Each phase should follow the same pattern used so far: migrations → services with server-side rules →
API → UI → integration + e2e tests → docs.

## 11. Production readiness checklist (open items)
The full list, with go-live steps, is `docs/RELEASE_CHECKLIST.md`. Summary:
- [ ] Managed PostgreSQL (or a server) with scheduled `backup.sh`, weekly `backup-drill.sh`, off-site encrypted copies of backup sets (the `backup` service does all three, once a Google Drive is connected: `docs/DEPLOYMENT.md` §7), and point-in-time recovery decided
- [ ] Secrets in a secret manager; rotate the JWT signing key procedure documented
- [ ] Production host name, DNS and certificate e-mail decided; TLS and HSTS verified on the real domain
- [ ] Central logging and alerting connected to `/health/ready`, `/metrics` and JSON logs, using the rules in `docs/RUNBOOK.md`
- [x] CI run green on GitHub (run 48350087409, all jobs)
- [ ] Staging server prepared per `docs/DEPLOYMENT.md`; first staging deployment and browser tests against it
- [ ] Mobile app: built and tested on real Android and iOS devices against staging (including app lock, biometric prompt, screenshot blocking and the app-switcher cover); release signing keys and store accounts (yours) set up; `RAJEX_API_URL` of production in the release build
- [x] Phase 8 complete and verified in the build environment (see 7b and `docs/RELEASE_CHECKLIST.md` part A)
- [ ] GST/TDS rules verified against current official requirements
- [ ] Each company's tax setup (rate slabs, TDS sections and thresholds, B2CL limit, HSN digits, LUT) entered and reviewed by a tax professional
- [ ] E-invoice / e-way bill: authorised provider chosen, adapter built to the current schema, credentials in the secret store, sandbox end-to-end tests passed — until then the feature stays non-operational
