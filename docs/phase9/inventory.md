# Phase 9 — Inventory

Alternate units of measure, two-step (in-transit) transfers, serial numbers, hard stock reservations and landed cost.
Purchase returns and supplier debit notes are a separate Phase 9 group and are not part of this one.

Migration: `P9Inventory` (`backend/src/Rajex.Infrastructure/Persistence/Migrations/20261211135634_P9Inventory.cs`).
No new permissions: every action uses the existing inventory, sales and purchasing permissions listed below.

## Delivered

| Feature | What it does | Rules (all enforced on the server) |
|---|---|---|
| **Alternate units** | An item keeps its stock unit and may have up to 20 alternate units, each with a factor (1 alternate unit = *factor* stock units, e.g. 1 BOX = 12 NOS). Purchase orders and sales orders/quotations (and direct sales-invoice lines) may use any of the item's units; GRNs, supplier invoices, deliveries, order-linked sales invoices and credit notes inherit the unit of the line they come from. Screens show both units (e.g. "2 BOX = 24 NOS"). | Factor > 0, ≤ 1,000,000, at most 6 decimals; an alternate unit cannot be the stock unit or appear twice. Stock quantity = document quantity × factor, rounded half away from zero to 3 decimals (the scale of every stock quantity). The document quantity must suit its own unit (whole numbers for whole-number units) and the converted quantity must suit the stock unit. Stock is valued at the line amount (quantity × rate in the document unit); the rate per stock unit is rate ÷ factor to 4 decimals (display only). Existing documents and lines in the stock unit have factor 1. Reports (availability: reserved, on order) are converted to stock units. An item without alternate units behaves as before: the unit text sent for an item line is replaced by the stock unit. |
| **Serial numbers** | Per-item "track serial numbers" flag. GRNs and inward adjustments capture exactly one serial per stock unit; deliveries, issues, transfers and sales returns name existing serials (the screens list the in-stock serials of the item in that warehouse to pick from). Serial list (filter by item, warehouse, status, search) and serial history (every movement with its document). | A serial is unique per item within the company (unique index). Normalised to upper case; 1–60 letters, digits, `- _ / .`. Receipt of a serial that is in stock (or in transit) is refused; an issue must name serials in stock in that warehouse. Serial tracking needs a whole-number stock unit, is not combined with batch tracking, and cannot be switched on or off once the item has stock movements. Physical-count adjustments are refused for serial items (use receipts/issues that name the serials). A sales return must name serials that left on that delivery line. Reversals move the serials back (a reversed receipt needs the serial still in stock there). Movement↔serial links are append-only (database trigger). |
| **Two-step transfers** | Transfer mode *OneStep* (unchanged behaviour, default) or *TwoStep*. Dispatch takes the stock out of the source warehouse into Goods in Transit; the destination receives it fully or in parts (receipts are idempotent with `Idempotency-Key`); what never arrives is written off as a loss by an approver. In-transit report (with ledger reconciliation). Destination-branch users can see and receive transfers into their branch. | Dispatch: stock leaves at carrying cost (FEFO batches / chosen serials); journal Dr Goods in Transit (1145) / Cr item inventory ledgers, **in the source branch**. Receipt: each received quantity comes in at its dispatch cost, batch by batch, proportionally to the paisa (the last unit takes the remainder); journal Dr inventory / Cr Goods in Transit, **in the destination branch**; serials must be ones dispatched on that line. Over-receipt refused. Shortage write-off: needs `inventory.approve`, a reason, and a different person from the creator and the dispatcher (maker-checker); writes off everything still in transit: Dr chosen expense ledger (default Inventory Adjustments) / Cr Goods in Transit, in the destination branch (where the loss is found); serials still in transit become "Out"; status → Received. Cancel (needs `inventory.approve`): reverses receipts, the write-off and the dispatch (stock movements and journals) — blocked if received stock has been used. Goods in Transit is blocked for manual journals and purchase lines. |
| **Hard reservations** | Company setting "Hard stock reservations". When on, approving a sales order reserves free stock; another order's dispatch may not consume it. "Reserve stock" button tops up an approved order when stock arrives later. Order lines show the reserved quantity; availability shows reservations. | Scope: item × the order's branch (all its warehouses), in stock units. On approval each line reserves min(open quantity, branch on hand − other orders' reservations). Dispatch check: quantity ≤ branch on hand − reservations of *other* orders, else `delivery.reserved`. Approvals and dispatches lock the item's stock balances in every warehouse of the branch first, so two concurrent requests cannot use the same free stock. Released by dispatch (up to the quantity dispatched) and fully on close/cancel; a cancelled challan puts its quantity back on reservation. Switching the setting off clears all reservations (audited); with it off, availability shows reserved = ordered-not-delivered as before (report only) and dispatch is first come, first served. |
| **Landed cost voucher** | Freight, duty, insurance or other charges apportioned over the stock lines of one or more posted GRNs of a branch, by value or by quantity. Optional link to the service supplier's posted invoice (the "bill"). Draft shows a preview; posting capitalises/expenses; posted vouchers can be reversed. | See "Landed cost rule" below. Create/edit: `inventory.adjust`; post and reverse: `inventory.approve`; post is maker-checker when the company requires stock-adjustment approval, and within the user's approval limit. Create is idempotent. A GRN cannot be cancelled while a live voucher includes it (`grn.landed_cost`). Posted vouchers, their charges, receipts and allocations are immutable (database triggers). |

### Landed cost rule (precise)

1. **Total** = sum of the charges (rupees and paise, each > 0).
2. **Basis** per GRN stock line: *Value* = the GRN line amount (quantity × PO rate, before GST); *Quantity* = the line's quantity in stock units.
3. **Apportionment**: total × basis ÷ sum of bases, rounded *down* to the paisa; the paise left over go one each to the lines with the largest remainders (earlier lines first on ties), so the shares add up exactly to the total.
4. **On hand** for a line, measured when the voucher is posted:
   - FIFO: the quantity still remaining in that receipt's cost layer.
   - Weighted average: the item's quantity on hand in that warehouse, attributed to the voucher's GRN lines of that item and warehouse, most recent receipt first, each up to its received quantity.
5. **Split** of a line's share: capitalised = share × on hand ÷ received quantity, to the paisa (the whole share when everything is still on hand); expensed = share − capitalised.
6. **Posting**: the capitalised part raises the stock value (a zero-quantity revaluation movement; under FIFO it is added to the receipt's layer, so later issues from that layer carry it); the expensed part was already issued. Journal: Dr item inventory ledgers (capitalised), Dr item cost-of-goods-sold ledgers (expensed), Cr the charge account (default 1146 Landed Cost Clearing — book the forwarder's/customs bill as a supplier invoice debiting 1146, then the voucher clears it).
7. **Bill check**: if a supplier invoice is linked it must be posted, and the voucher total may not exceed that invoice's lines debited to the charge account less other live vouchers against it.
8. **Reversal**: opposite revaluation movements and a reversal journal; refused (`landed_cost.stock_moved`) once the item has moved in that warehouse after the voucher (the exact value is no longer all there).

### Cross-branch accounting of transfers

- *One-step*: no journal (unchanged from Phase 4); the value stays in the same inventory ledger, so branch-wise trial balances do not move the value between branches.
- *Two-step*: dispatch posts Dr Goods in Transit / Cr Inventory in the **source** branch; receipts post Dr Inventory / Cr Goods in Transit in the **destination** branch; a shortage posts Dr loss / Cr Goods in Transit in the **destination** branch. Company-wide, the Goods in Transit balance always equals the value still in transit (the in-transit report shows and checks this). Branch-wise, Goods in Transit carries a debit in the source branch and credits in the destination branch; for a completed transfer the two cancel only at company level, and their sum is always the value still in transit. There is no separate inter-branch (head-office/branch) account.

### Screens

Items (alternate units editor, serial flag), purchase order / sales order / quotation lines (unit picker), receive goods (serial entry, stock-unit equivalent), delivery challan, stock adjustment, stock transfer and sales return (serial pickers), stock transfer detail (dispatch, receive, write off, receipts list), Goods in transit, Serial numbers (+ history), Landed cost (list, new, detail with apportionment), sales order (reserved quantity, Reserve stock), Company setup (hard reservations toggle). Sidebar: Goods in transit, Serial numbers, Landed cost.

### API

- `POST stock-transfers/{id}/receive` (Idempotency-Key), `POST stock-transfers/{id}/write-off-shortage`, `GET inventory/in-transit`; transfer body gains `mode`, lines gain `serialNos`.
- `GET serial-numbers`, `GET serial-numbers/history?serialNo=&itemId=`.
- `GET/POST landed-costs`, `GET/PUT landed-costs/{id}`, `POST landed-costs/{id}/post`, `POST landed-costs/{id}/cancel`.
- `POST sales-orders/{id}/reserve-stock`; company PUT gains `hardStockReservations`.
- Items gain `trackSerial`, `alternateUnits[{unitId, factor}]`; PO/sales lines gain `unitFactor` (and `reservedQuantity` on order lines); GRN/delivery/adjustment/credit-note lines gain `serialNos`; GRN lines show `stockQuantity`.

### Database

New tables: `item_units`, `serial_numbers`, `stock_movement_serials`, `stock_transfer_receipts`, `stock_transfer_receipt_lines`, `landed_cost_vouchers`, `landed_cost_charges`, `landed_cost_receipts`, `landed_cost_allocations`. New columns on items, companies, transfer/line, order/quotation/invoice/PO lines (`unit_factor numeric(18,6)` default 1 with a check > 0), GRN/delivery/adjustment/credit-note lines (`serial_nos text[]`), sales order lines (`reserved_quantity`). The stock-movement check now allows zero-quantity movements only for landed cost. Accounts 1145 Goods in Transit and 1146 Landed Cost Clearing are added to the default chart and back-filled for existing companies. Integrity triggers: updated guards for items, GRN/delivery/adjustment lines (serials immutable once posted), stock transfers (allowed status transitions, received/shortage quantities only grow), and new guards / append-only triggers for landed cost tables, serial links and transfer receipts. The custom SQL is at the **end** of `Up()` because the triggers refer to the new tables and columns.

## Left out, and why

- **Partial shortage write-off.** The write-off takes everything still in transit and closes the transfer; a later surplus arrival would need a new transfer. Keeps the in-transit balance simple and auditable.
- **Serial-level costing.** Serial items are still valued by weighted average / FIFO like any other item; the serial records where a unit is, not its own cost.
- **Serial + batch on the same item**, and **physical counts of serial items**: refused rather than half-supported.
- **Reservations do not block stock adjustments or transfers**; only deliveries (sales dispatch) are checked. Reservations are not refilled automatically when stock arrives (use *Reserve stock*).
- **Unit choice on supplier invoices / GRNs** is not separate: they follow the PO line's unit. A supplier invoice billed in a different unit than ordered must be entered in the PO unit.
- **Landed cost on stock transferred out** of the receiving warehouse counts as issued (expensed), under both methods; it does not follow the goods to the new warehouse.
- **Landed cost reversal after the stock moved** is refused instead of re-computing a partial reversal.

## Limitations

- Landed cost is computed at posting; a voucher posted long after the receipt expenses whatever has been issued since, by design.
- The branch-wise Goods in Transit split described above is intentional; there is no automatic inter-branch settlement entry.
- The in-transit report's ledger reconciliation is shown only to users with all-branch access and `reports.view`.

## Tests run (actual results)

- Backend: `RAJEX_TEST_PG=… dotnet test` — **321 passed, 0 failed, 0 skipped** (300 existing + 8 new integration tests in `tests/Rajex.Tests/Integration/P9InventoryTests.cs` + 13 unit test cases in `tests/Rajex.Tests/Unit/InventoryPhase9RulesTests.cs`).
- `dotnet build -warnaserror`: 0 warnings, 0 errors.
- `dotnet ef migrations has-pending-model-changes`: no changes.
- Frontend: `npm run lint` clean, `npx tsc --noEmit` clean, `npm run build` succeeded.
- Playwright (API on :5183, web on :3183, fresh database): `p9-inventory.spec.ts` passed; full run of all specs including `accounting.spec.ts` and `inventory.spec.ts`: **20 passed, 0 failed**.
