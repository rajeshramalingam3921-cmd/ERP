"use client";
import { useEffect, useMemo, useRef, useState } from "react";
import Link from "@/components/Link";
import { api, download } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { MODE_LABEL, money, qtyFmt, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { Customer, Paged, Warehouse } from "@/lib/types";
import type { PosCheckoutResult, PosItemLookup } from "@/lib/phase11Types";
import { Alert, Badge, Button, Field, PageHeader } from "@/components/ui";
import { rich, useT } from "@/lib/i18n";

type CartLine = { item: PosItemLookup; quantity: number; rate: number; discountPercent: number };

export default function PosPage() {
  const tl = useT();
  const c = useCompany();
  const { data: warehouses } = useApi<Warehouse[]>(`${c.base}/warehouses`);
  const { data: custPage } = useApi<Paged<Customer>>(`${c.base}/customers?pageSize=200`);
  const customers = custPage?.items ?? [];
  const cashBank = useMemo(() => c.accounts.filter((a) => !a.isGroup && a.isActive && (a.subtype === "Cash" || a.subtype === "Bank")), [c.accounts]);

  const [branchId, setBranchId] = useState(c.branches[0]?.id ?? "");
  const [warehouseId, setWarehouseId] = useState("");
  const [customerId, setCustomerId] = useState("");
  const [depositAccountId, setDepositAccountId] = useState("");
  const [paymentMode, setPaymentMode] = useState<"Cash" | "Upi" | "BankTransfer">("Cash");
  const [paymentReference, setPaymentReference] = useState("");
  const [tendered, setTendered] = useState("");
  const [search, setSearch] = useState("");
  const [catalog, setCatalog] = useState<PosItemLookup[]>([]);
  const [cart, setCart] = useState<CartLine[]>([]);
  const [lastSale, setLastSale] = useState<PosCheckoutResult | null>(null);
  const scanRef = useRef<HTMLInputElement>(null);
  const act = useAction();

  const effectiveWh = warehouseId || warehouses?.[0]?.id || "";
  const effectiveDeposit = depositAccountId || cashBank[0]?.id || "";

  useEffect(() => {
    if (!effectiveWh) return;
    const qs = new URLSearchParams({ warehouseId: effectiveWh });
    if (search.trim()) qs.set("search", search.trim());
    if (customerId) qs.set("customerId", customerId);
    void api<PosItemLookup[]>(`${c.base}/pos/items?${qs}`).then(setCatalog).catch(() => {});
  }, [c.base, effectiveWh, search, customerId]);

  const addToCart = (item: PosItemLookup) => {
    setCart((prev) => {
      const idx = prev.findIndex((x) => x.item.id === item.id);
      if (idx >= 0) return prev.map((x, i) => i === idx ? { ...x, quantity: x.quantity + 1 } : x);
      return [...prev, { item, quantity: 1, rate: item.rate, discountPercent: 0 }];
    });
  };

  const onScanKeyDown = (e: React.KeyboardEvent<HTMLInputElement>) => {
    if (e.key === "Enter" && search.trim()) {
      e.preventDefault();
      const q = search.trim().toLowerCase();
      const exact = catalog.find((x) => x.barcode?.toLowerCase() === q || x.code.toLowerCase() === q) ?? catalog[0];
      if (exact) { addToCart(exact); setSearch(""); }
    }
  };

  const totals = useMemo(() => {
    let taxable = 0; let tax = 0;
    for (const l of cart) {
      const gross = l.quantity * l.rate;
      const net = gross - (gross * l.discountPercent / 100);
      const t = net * l.item.gstRate / 100;
      taxable += net; tax += t;
    }
    return { taxable: Math.round(taxable * 100) / 100, tax: Math.round(tax * 100) / 100, total: Math.round((taxable + tax) * 100) / 100 };
  }, [cart]);

  const tenderedNum = tendered ? Number(tendered) : totals.total;
  const changeDue = Math.max(0, Math.round((tenderedNum - totals.total) * 100) / 100);

  const checkout = async () => {
    if (!cart.length || !effectiveWh || !effectiveDeposit) return;
    const res = await act.run(() => api<PosCheckoutResult>(`${c.base}/pos/checkout`, {
      method: "POST",
      headers: { "Idempotency-Key": crypto.randomUUID() },
      body: {
        branchId, warehouseId: effectiveWh, customerId: customerId || null, saleDate: todayIso(),
        depositAccountId: effectiveDeposit, paymentMode, paymentReference: paymentReference || null,
        amountTendered: tenderedNum,
        lines: cart.map((l) => ({ itemId: l.item.id, quantity: l.quantity, rate: l.rate, discountPercent: l.discountPercent })),
      },
    }), tl("POS bill posted & paid."));
    if (res) {
      setLastSale(res);
      setCart([]);
      setTendered("");
      setPaymentReference("");
      setTimeout(() => scanRef.current?.focus(), 50);
    }
  };

  return (
    <div className="stack">
      <PageHeader title="Retail POS billing" subtitle="Single-click counter checkout: stock issue, COGS, GST tax invoice & instant payment settlement" />
      {act.error && <Alert>{act.error}</Alert>}
      {act.notice && lastSale && (
        <Alert kind="success">
          {rich(tl("Bill {bill} settled via {receipt} · Total {total} · Change due: {change}", { receipt: lastSale.receiptNumber }), {
            bill: <strong><Link href={`${c.path}/sales-invoices/${lastSale.invoiceId}`}>{lastSale.invoiceNumber}</Link></strong>,
            total: <strong>{money(lastSale.totalAmount)}</strong>, change: <strong>{money(lastSale.changeDue)}</strong> })} &nbsp;
          <Button variant="secondary" onClick={() => void download(`${c.base}/pos/receipt/${lastSale.invoiceId}/pdf`, `pos_${lastSale.invoiceNumber.replace(/\//g, "-")}.pdf`)}>{tl("Print 80mm Receipt PDF")}</Button>
        </Alert>
      )}

      <div className="card"><div className="card-body grid grid-4">
        <Field label="Branch">
          <select value={branchId} onChange={(e) => setBranchId(e.target.value)}>
            {c.branches.map((b) => <option key={b.id} value={b.id}>{b.code} · {b.name}</option>)}
          </select>
        </Field>
        <Field label="Warehouse">
          <select value={effectiveWh} onChange={(e) => setWarehouseId(e.target.value)}>
            {(warehouses ?? []).map((w) => <option key={w.id} value={w.id}>{w.code} · {w.name}</option>)}
          </select>
        </Field>
        <Field label="Customer (blank = Walk-in B2C)">
          <select value={customerId} onChange={(e) => setCustomerId(e.target.value)}>
            <option value="">{tl("Walk-in Customer (B2C)")}</option>
            {customers.map((x) => <option key={x.id} value={x.id}>{x.code} · {x.name}</option>)}
          </select>
        </Field>
        <Field label="Deposit ledger">
          <select value={effectiveDeposit} onChange={(e) => setDepositAccountId(e.target.value)}>
            {cashBank.map((a) => <option key={a.id} value={a.id}>{a.code} · {a.name}</option>)}
          </select>
        </Field>
      </div></div>

      <div className="grid grid-3">
        <div className="stack">
          <div className="card"><div className="card-body stack">
            <Field label="Scan barcode or search SKU / item name (press Enter to add)">
              <input ref={scanRef} value={search} onChange={(e) => setSearch(e.target.value)} onKeyDown={onScanKeyDown}
                placeholder={tl("Scan barcode, SKU, or item name…")} autoFocus />
            </Field>
            <div className="table-wrap" style={{ maxHeight: 240, overflowY: "auto" }}><table className="table">
              <thead><tr><th>{tl("Code")}</th><th>{tl("Item")}</th><th className="num">{tl("Stock")}</th><th className="num">{tl("Rate")}</th><th className="num">{tl("GST%")}</th><th /></tr></thead>
              <tbody>
                {catalog.map((it) => (
                  <tr key={it.id}>
                    <td className="mono">{it.code}</td>
                    <td>{it.name} {it.barcode && <span className="small muted">({it.barcode})</span>}</td>
                    <td className="num">{it.type === "Stock" ? qtyFmt(it.onHand) : <Badge tone="neutral">{tl("Service")}</Badge>}</td>
                    <td className="num">{money(it.rate)}</td>
                    <td className="num">{it.gstRate}%</td>
                    <td className="num"><Button variant="secondary" onClick={() => addToCart(it)}>{tl("+ Add")}</Button></td>
                  </tr>
                ))}
              </tbody>
            </table></div>
          </div></div>

          <div className="card">
            <div className="card-head"><h2>{tl("Cart ({count} items)", { count: cart.length })}</h2>{cart.length > 0 && <Button variant="ghost" onClick={() => setCart([])}>{tl("Clear cart")}</Button>}</div>
            <div className="table-wrap"><table className="table">
              <thead><tr><th>{tl("Item")}</th><th className="num">{tl("Qty")}</th><th className="num">{tl("Rate (₹)")}</th><th className="num">{tl("Disc %")}</th><th className="num">{tl("GST %")}</th><th className="num">{tl("Line total")}</th><th /></tr></thead>
              <tbody>
                {cart.length === 0 ? <tr><td colSpan={7} className="muted">{tl("Scan or click an item above to start billing.")}</td></tr> : cart.map((l, idx) => {
                  const net = l.quantity * l.rate * (1 - l.discountPercent / 100);
                  const tot = net * (1 + l.item.gstRate / 100);
                  return (
                    <tr key={l.item.id}>
                      <td><strong>{l.item.code}</strong> · {l.item.name}</td>
                      <td><input type="number" step="1" min="0.001" value={l.quantity} onChange={(e) => setCart(cart.map((x, i) => i === idx ? { ...x, quantity: Number(e.target.value) || 0 } : x))} style={{ width: 72 }} /></td>
                      <td><input type="number" step="0.01" value={l.rate} onChange={(e) => setCart(cart.map((x, i) => i === idx ? { ...x, rate: Number(e.target.value) || 0 } : x))} style={{ width: 92 }} /></td>
                      <td><input type="number" step="0.5" value={l.discountPercent} onChange={(e) => setCart(cart.map((x, i) => i === idx ? { ...x, discountPercent: Number(e.target.value) || 0 } : x))} style={{ width: 68 }} /></td>
                      <td className="num">{l.item.gstRate}%</td>
                      <td className="num"><strong>{money(tot)}</strong></td>
                      <td><Button variant="ghost" onClick={() => setCart(cart.filter((_, i) => i !== idx))}>✕</Button></td>
                    </tr>
                  );
                })}
              </tbody>
            </table></div>
          </div>
        </div>

        <div className="card"><div className="card-body stack">
          <h2>{tl("Checkout summary")}</h2>
          <dl className="meta-list">
            <dt>{tl("Taxable value")}</dt><dd className="num">{money(totals.taxable)}</dd>
            <dt>{tl("Estimated GST")}</dt><dd className="num">{money(totals.tax)}</dd>
            <dt><strong>{tl("Grand total")}</strong></dt><dd className="num"><strong>{money(totals.total)}</strong></dd>
          </dl>
          <div className="row gap-sm">
            {(["Cash", "Upi", "BankTransfer"] as const).map((m) => (
              <Button key={m} variant={paymentMode === m ? "primary" : "secondary"} onClick={() => setPaymentMode(m)}>{m === "BankTransfer" ? tl("Card / Bank") : tl(MODE_LABEL[m])}</Button>
            ))}
          </div>
          {paymentMode !== "Cash" && (
            <Field label="UPI / Card / UTR reference"><input value={paymentReference} onChange={(e) => setPaymentReference(e.target.value)} placeholder={tl("UTR / Auth code")} /></Field>
          )}
          <Field label="Amount tendered (₹)">
            <input type="number" step="0.01" value={tendered} onChange={(e) => setTendered(e.target.value)} placeholder={String(totals.total)} />
          </Field>
          <div className="stat" style={{ padding: 12, background: "var(--surface-2)", borderRadius: 8 }}>
            <div className="stat-label">{tl("Change due")}</div>
            <div className="stat-value">{money(changeDue)}</div>
          </div>
          <Button variant="primary" busy={act.busy} disabled={cart.length === 0 || totals.total <= 0} onClick={() => void checkout()}>
            {tl("Complete Sale & Settle ({amount})", { amount: money(totals.total) })}
          </Button>
        </div></div>
      </div>
    </div>
  );
}
