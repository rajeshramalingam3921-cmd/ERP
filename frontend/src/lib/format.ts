/** Company display settings (Administration → Localization). Display only: the API stores and posts the same values whatever is chosen. */
export type DateDisplayFormat = "DayMonthNameYear" | "DayMonthYearSlash" | "MonthDayYearSlash" | "IsoDate";
export type NumberGrouping = "Indian" | "International";
export interface DisplaySettings { timeZone: string; dateFormat: DateDisplayFormat; numberGrouping: NumberGrouping }
export const DEFAULT_DISPLAY: DisplaySettings = { timeZone: "Asia/Kolkata", dateFormat: "DayMonthNameYear", numberGrouping: "Indian" };

let display: DisplaySettings = DEFAULT_DISPLAY;
let inr = new Intl.NumberFormat("en-IN", { minimumFractionDigits: 2, maximumFractionDigits: 2 });
let compact = new Intl.NumberFormat("en-IN", { notation: "compact", maximumFractionDigits: 1 });
let qty = new Intl.NumberFormat("en-IN", { maximumFractionDigits: 3 });

function safeZone(tz: string): string {
  try { new Intl.DateTimeFormat("en-IN", { timeZone: tz }); return tz; } catch { return "UTC"; }
}

/** Applies the company's display settings to every formatter below. Called by the company layout. */
export function setDisplaySettings(s: DisplaySettings | null | undefined) {
  display = s ? { ...s, timeZone: safeZone(s.timeZone) } : DEFAULT_DISPLAY;
  const locale = display.numberGrouping === "International" ? "en-US" : "en-IN";
  inr = new Intl.NumberFormat(locale, { minimumFractionDigits: 2, maximumFractionDigits: 2 });
  compact = new Intl.NumberFormat(locale, { notation: "compact", maximumFractionDigits: 1 });
  qty = new Intl.NumberFormat(locale, { maximumFractionDigits: 3 });
}
export const displaySettings = () => display;

/** In a right-to-left page "24 Dec 2026" would read "Dec 2026 24"; a left-to-right mark in front keeps the parts in order. */
const ltr = (s: string) => (typeof document !== "undefined" && document.documentElement.dir === "rtl" ? `\u200e${s}` : s);

/** Day, month and year in the chosen order. `zone` is UTC for plain dates (they are calendar days, not instants). */
function formatDay(d: Date, zone: string): string {
  const parts = new Intl.DateTimeFormat("en-GB", { timeZone: zone, day: "2-digit", month: "2-digit", year: "numeric" }).formatToParts(d);
  const p = (t: string) => parts.find((x) => x.type === t)?.value ?? "";
  switch (display.dateFormat) {
    case "DayMonthYearSlash": return `${p("day")}/${p("month")}/${p("year")}`;
    case "MonthDayYearSlash": return `${p("month")}/${p("day")}/${p("year")}`;
    case "IsoDate": return `${p("year")}-${p("month")}-${p("day")}`;
    default: return d.toLocaleDateString("en-IN", { timeZone: zone, day: "2-digit", month: "short", year: "numeric" });
  }
}

/** Amount with Indian digit grouping, e.g. 12,34,567.89. */
export const money = (n: number | null | undefined) => (n === null || n === undefined ? "" : inr.format(n));
/** Blank for zero — keeps debit/credit columns readable. */
export const moneyOrBlank = (n: number) => (n === 0 ? "" : inr.format(n));
export const moneyCompact = (n: number) => `₹${compact.format(n)}`;

export const date = (iso: string | null | undefined) => {
  if (!iso) return "";
  return ltr(iso.length === 10 ? formatDay(new Date(`${iso}T00:00:00Z`), "UTC") : formatDay(new Date(iso), display.timeZone));
};
/** A moment in time, shown in the company's time zone. */
export const dateTime = (iso: string | null | undefined) => {
  if (!iso) return "";
  const d = new Date(iso);
  const time = d.toLocaleTimeString("en-IN", { timeZone: display.timeZone, hour: "2-digit", minute: "2-digit" });
  return ltr(display.dateFormat === "DayMonthNameYear"
    ? d.toLocaleString("en-IN", { timeZone: display.timeZone, dateStyle: "medium", timeStyle: "short" })
    : `${formatDay(d, display.timeZone)}, ${time}`);
};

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
  Approved: "Approved", Rejected: "Rejected", Closed: "Closed", InProgress: "In progress",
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

export const qtyFmt = (n: number) => qty.format(n);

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
/** What a journal was posted by: the API's sourceType values. */
export const JOURNAL_SOURCE_LABEL: Record<string, string> = {
  ManualJournal: "Manual journal", YearEndClosing: "Year-end closing", ContraVoucher: "Contra voucher", TdsChallan: "TDS challan", AssetTransaction: "Asset transaction",
  DepreciationRun: "Depreciation run", GoodsReceipt: "Goods receipt", SupplierInvoice: "Supplier invoice", SupplierDebitNote: "Supplier debit note", SupplierPayment: "Supplier payment",
  LandedCost: "Landed cost", Delivery: "Delivery", SalesInvoice: "Sales invoice", PosCogs: "POS cost of goods sold", CustomerNote: "Customer credit / debit note", CustomerReceipt: "Customer receipt",
  CustomerRefund: "Customer refund", StockAdjustment: "Stock adjustment", StockTransfer: "Stock transfer", ProductionIssue: "Production issue", ProductionReceipt: "Production receipt",
  JobWorkDispatch: "Job work dispatch", JobWorkReceipt: "Job work receipt", PayrollRun: "Payroll run", SalaryPayment: "Salary payment", EmployeeAdvance: "Employee advance",
  ProvisionRun: "Provision run", FinalSettlement: "Final settlement", FinalSettlementPayment: "Final settlement payment",
};
export const ADJUSTMENT_KIND_LABEL: Record<string, string> = { Opening: "Opening stock", Receipt: "Stock receipt", Issue: "Stock issue", Count: "Physical count" };

/** "InProgress" → "In progress": the readable form of a name the API sends, for lists that have no label map of their own. */
export const words = (s: string) => s.replace(/([a-z])([A-Z])/g, (_, a: string, b: string) => `${a} ${b.toLowerCase()}`);
