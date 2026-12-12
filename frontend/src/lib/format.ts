const inr = new Intl.NumberFormat("en-IN", { minimumFractionDigits: 2, maximumFractionDigits: 2 });
const compact = new Intl.NumberFormat("en-IN", { notation: "compact", maximumFractionDigits: 1 });

/** Amount with Indian digit grouping, e.g. 12,34,567.89. */
export const money = (n: number | null | undefined) => (n === null || n === undefined ? "" : inr.format(n));
/** Blank for zero — keeps debit/credit columns readable. */
export const moneyOrBlank = (n: number) => (n === 0 ? "" : inr.format(n));
export const moneyCompact = (n: number) => `₹${compact.format(n)}`;

export const date = (iso: string | null | undefined) => {
  if (!iso) return "";
  const d = new Date(iso.length === 10 ? `${iso}T00:00:00` : iso);
  return d.toLocaleDateString("en-IN", { day: "2-digit", month: "short", year: "numeric" });
};
export const dateTime = (iso: string | null | undefined) => (iso ? new Date(iso).toLocaleString("en-IN", { dateStyle: "medium", timeStyle: "short" }) : "");

export const todayIso = () => {
  const d = new Date();
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, "0")}-${String(d.getDate()).padStart(2, "0")}`;
};

/** Financial year containing `iso`, for a company whose year starts in `startMonth`. */
export function fyRange(startMonth: number, iso = todayIso()): { from: string; to: string } {
  const [y, m] = iso.split("-").map(Number);
  const startYear = m >= startMonth ? y : y - 1;
  const from = `${startYear}-${String(startMonth).padStart(2, "0")}-01`;
  const end = new Date(startYear + 1, startMonth - 1, 0);
  const to = `${end.getFullYear()}-${String(end.getMonth() + 1).padStart(2, "0")}-${String(end.getDate()).padStart(2, "0")}`;
  return { from, to };
}

export const STATUS_LABEL: Record<string, string> = { InTransit: "In transit", InStock: "In stock", Out: "Out",
  Draft: "Draft", PendingApproval: "Pending approval", Posted: "Posted", Reversed: "Reversed", Cancelled: "Cancelled",
  Approved: "Approved", Rejected: "Rejected", Closed: "Closed",
  Pending: "Pending", Capitalised: "In use", Disposed: "Disposed", Active: "Active", Exited: "Exited", Superseded: "Superseded",
  Sent: "Sent", Accepted: "Accepted", Lost: "Lost", Dispatched: "Dispatched", Delivered: "Delivered",
};

export const NOTE_REASON_LABEL: Record<string, string> = { SalesReturn: "Sales return", PriceAdjustment: "Price adjustment", Discount: "Discount", Deficiency: "Deficiency", Other: "Other" };

export const MATCH_LABEL: Record<string, string> = { NotApplicable: "No PO", Matched: "Matched", Exception: "Exception" };
export const MODE_LABEL: Record<string, string> = { BankTransfer: "Bank transfer", Cheque: "Cheque", Upi: "UPI", Cash: "Cash", Other: "Other" };

/** Parses a quantity (up to 3 decimals) or rate (up to 4 decimals); null when invalid. */
export function parseDecimal(s: string, decimals: number): number | null {
  const t = s.replace(/,/g, "").trim();
  if (t === "") return null;
  if (!new RegExp(`^\\d+(\\.\\d{1,${decimals}})?$`).test(t)) return null;
  return Number(t);
}

/** qty × rate rounded half away from zero to paise, matching the server. */
export const lineAmount = (qty: number, rate: number) => {
  const v = qty * rate;
  return Math.sign(v) * Math.round(Math.abs(v) * 100 + 1e-9) / 100;
};

export const qtyFmt = (n: number) => n.toLocaleString("en-IN", { maximumFractionDigits: 3 });

/** Parses a user-typed amount. Rejects more than 2 decimals rather than silently rounding. */
export function parseAmount(s: string): number | null {
  const t = s.replace(/,/g, "").trim();
  if (t === "") return 0;
  if (!/^\d+(\.\d{1,2})?$/.test(t)) return null;
  return Number(t);
}

/** Sums money exactly by working in paise. */
export const sumPaise = (xs: number[]) => xs.reduce((a, x) => a + Math.round(x * 100), 0) / 100;

/** Rupee amount with the sign before the symbol: −₹35,000.50. */
export const rupees = (n: number) => (n < 0 ? `−₹${inr.format(-n)}` : `₹${inr.format(n)}`);

export const SOURCE_LABEL: Record<string, string> = {
  GoodsReceipt: "Goods receipt", Delivery: "Delivery", CustomerNote: "Sales return", StockAdjustment: "Stock adjustment", StockTransfer: "Stock transfer",
  SupplierDebitNote: "Purchase return", LandedCost: "Landed cost",
};
export const ADJUSTMENT_KIND_LABEL: Record<string, string> = { Opening: "Opening stock", Receipt: "Stock receipt", Issue: "Stock issue", Count: "Physical count" };
