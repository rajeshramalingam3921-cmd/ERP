# Phase 9 — Accounting group

_Supplier debit notes and purchase returns, contra vouchers, customer refunds, supplier quotations with comparison._

## Delivered

| Area | Delivered |
|---|---|
| Supplier debit notes / purchase returns | Against one **posted** supplier invoice, per bill line (quantity × rate; GST at the bill line's rate and the bill's supply type). Reasons: purchase return, price adjustment, shortage, other. Draft → submit → (approval by a different user with `purchase.approve` when the company's purchasing-approval switch is on, within that user's approval limit) → posted; reject back to draft with a reason; number `SDN/…` assigned when posted. Idempotency key on create; approve/submit retries do not post twice. |
| Purchase returns of stock | Lines whose bill line came from a goods receipt of a **stock item** take the goods out of the warehouse (default: the receiving warehouse) **at the cost they came in at on that goods receipt** (earlier returns of the same receipt line deducted). Negative-stock guard of the stock engine applies; for FIFO the receipt's own layer is consumed first. Batch-tracked items leave from the receipt's batch. |
| Debit note posting | Dr supplier payable (note total less TDS reversed, with the supplier as party) + Dr TDS payable (TDS reversed) / Cr inventory at stock cost (returns; any difference between billed value and stock cost goes to purchase price variance) / Cr the bill line's ledger for expense lines / Cr purchase price variance for value-only notes on stock lines / Cr input CGST, SGST or IGST. |
| Debit note caps | Per bill line, all posted and pending notes ≤ the billed taxable value; for returns, returned quantity ≤ billed quantity (and ≤ what is still open on the goods receipt line). The note's payable reduction ≤ the bill's outstanding (payable − payments − posted notes − pending notes). Re-checked under a row lock on the bill at submit and at posting. |
| TDS on debit notes | The bill's TDS is reversed in proportion to the taxable value debited; the note that brings debited value to the whole bill takes the exact remainder. **Refused** (`debit_note.tds_deposited`) once a TDS challan (posted or pending) covers the bill's section for the bill's month or a later month: deposited TDS cannot be reduced by a debit note (correct it with the tax department first). Pending-to-deposit and the yearly threshold aggregate net posted debit notes. |
| Debit note cancellation | Drafts/pending notes are cancelled by the maker; a posted note is reversed by a user with `purchase.approve`, with a reason and reversal date (reversing journal + stock reversal); the bill re-opens by the same amount. A bill with any non-cancelled debit note cannot be cancelled (`supplier_invoice.debit_notes`). |
| Reports reflecting debit notes | Supplier invoice outstanding and "open only" lists, payment allocation limits, supplier ledger (source link), payables aging (reconciles to the control account), GST inward register (negative "Debit note" rows on the note date; positive "Cancellation" rows on reversal; GST summary still reconciles to the ledgers), TDS register (negative rows), stock movement ledger (source "Purchase return"). |
| Contra vouchers | Cash deposit (cash → bank), cash withdrawal (bank → cash), bank transfer (bank → bank), cash transfer (cash → cash). Only active, non-group **Cash/Bank** ledgers; the two must differ; amount > 0 with 2 decimals. Own number series `CV/…` (assigned on create). Approval by a different user with `payments.approve` when the company's payment-approval switch is on (approval limit applies); otherwise posts when submitted. Posting Dr "to" / Cr "from". Posted vouchers reversed (reason + date) by `payments.approve`. Book lines appear in bank reconciliation for matching. |
| Customer refunds | Refund of an **unapplied receipt** (receipt amount not allocated to invoices; TDS is never refunded as cash) or a **posted credit note**. Refund ≤ what is left of that source after other posted and pending refunds, and ≤ the customer's ledger credit balance less other pending refunds. Source row then customer row are locked (`SELECT … FOR UPDATE`) at submit and posting, so two concurrent refunds cannot both take the same balance (integration-tested). Posting Dr customer receivable (party) / Cr bank or cash. Approval per payment-approval switch (`payments.approve`, maker-checker, limit). Reversal by `payments.approve`. A receipt or credit note with a refund against it cannot be cancelled (`receipt.refunded` / `note.refunded`). Customer ledger, receivables aging ("unapplied") and cash flow ("Refunds to customers") reflect it. "Refundable" endpoint/screen shows credit balance, pending refunds and per-source availability. |
| Supplier quotations | Recorded against an **approved** requisition: supplier, quotation date, valid-until, supplier reference, terms; per requisition line: quantity (≤ requisitioned), rate, GST %, delivery days (0–3650), ledger (defaults from the requisition line). One live quotation per supplier per requisition. Number `SQ/…`. No ledger effect. |
| Quotation comparison | Per requisition line every supplier's rate side by side with the **lowest rate highlighted**; per supplier taxable, GST, total, lines quoted, longest delivery; **lowest total highlighted** among quotations covering every line (or among all if none covers every line); expired quotations flagged. |
| Select winner → PO | Selecting a received, unexpired quotation creates a **draft purchase order** (rates, GST, ledgers, requisition-line links, expected date = order date + longest delivery days) in the same transaction, marks it Selected and the others Not selected; the PO then goes through normal PO approval. Requisition row locked; a filtered unique index allows only one Selected quotation per requisition; a winner whose PO was cancelled frees the requisition for a new choice. |
| Web screens | Debit notes & returns (list, create from the supplier invoice's "Debit note / return" button, detail with approve/reject/cancel and stock movements); Contra vouchers (list, new, detail); Refunds (list, new with refundable balances, detail); Supplier quotations (list, record from the requisition, detail with select/cancel, comparison page). Sidebar entries, dashboard approval links, ledger source links. |
| Database guards | Triggers: posted debit notes, contra vouchers and refunds are immutable except posted → cancelled, cancelled is final, only drafts can be deleted, lines of a submitted debit note cannot be added/removed/changed. Check constraints on amounts, totals, account pairs and source consistency. |

Permissions: no new permissions. Debit notes reuse `purchase.view` / `purchase.invoice` / `purchase.approve`; quotations `purchase.view` / `purchase.create`; contra vouchers `payments.create` / `payments.approve` (view also with `bank.view`); refunds `sales.view` / `receipts.create` / `payments.approve`.

API: `/api/v1/companies/{id}/supplier-debit-notes`, `/contra-vouchers`, `/customer-refunds` (+ `/refundable/{customerId}`), `/supplier-quotations` (+ `/comparison/{requisitionId}`, `/{id}/select`), each with `submit`/`approve`/`reject`/`cancel` (quotations: `select`/`cancel`).

Migration: `P9Accounting` (six new tables; no change to existing tables; integrity triggers in the `P9-CUSTOM-SQL` block at the **end** of `Up()` because the triggers need the new tables).

## Deliberately left out

- **Debit notes on bills without a posted bill** (e.g. returns straight from a goods receipt before invoicing): returns before billing are handled by not invoicing / adjusting the GRN; a debit note needs a posted bill to reverse.
- **Credit-note balances on customers:** under the existing rules a credit note is capped at its invoice's outstanding amount, so a credit note normally leaves no refundable balance. Refunds of credit notes are supported but are always limited by the customer's ledger credit balance.
- **Debit notes after TDS deposit:** refused rather than creating a TDS receivable/refund claim; handling a revised TDS return is outside the system.
- **Quotation requests sent to suppliers** (RFQ e-mails/portal): quotations are recorded as received.
- **Attachments** on the new documents: the attachment service has a fixed list of document types; adding these was left out to keep shared files untouched.

## Known limitations

- Item-level selection of different suppliers per line (split award) is not supported: one quotation wins the whole requisition (other suppliers can still be ordered manually).
- Contra vouchers do not check for a negative cash balance (as with other cash/bank postings in the system).
- In the e2e run the existing "Record receipt" page sometimes lost the first customer selection while loading; the spec re-selects until it sticks (also applies to the new refund page, which uses the same pattern).

## Tests run (actual results)

- `dotnet build -warnaserror` — 0 warnings, 0 errors.
- New integration tests `backend/tests/Rajex.Tests/Integration/P9AccountingTests.cs` (7 tests: purchase return stock/GST/payable/aging/GST registers/reversal/DB trigger; caps, rejection, PPV, outstanding cap after payment, return beyond stock; TDS proportional reversal and deposit refusal; contra kinds/validation/approval/reversal/reconciliation book lines; refunds caps/approval/concurrency/cancel block/ledger/aging/reversal; refund credit-balance cap; quotations validation/comparison/expiry/select → draft PO/approval).
- Full backend suite with `RAJEX_TEST_PG`: 307 passed, 0 failed, 0 skipped (final run).
- Frontend: `npm ci`, `npm run lint` (clean), `npx tsc --noEmit` (clean), `npm run build` (succeeded).
- E2E on API 5181 / web 3181 against a fresh database: `e2e/p9-accounting.spec.ts` 5/5 passed; the full Playwright run (all specs incl. `accounting.spec.ts`) 24/24 passed.
