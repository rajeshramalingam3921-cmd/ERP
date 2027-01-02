import { shownLanguage } from "./language";

/** Company display settings (Administration → Localization). The time zone also decides which day is today, here and in the API; what is stored already stays as it is. */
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

/**
 * In a right-to-left page "24 Dec 2026" would read "Dec 2026 24"; a left-to-right mark in front keeps the parts in order.
 * A date with an Arabic month reads in the page's own direction.
 */
const ltr = (s: string) => (typeof document !== "undefined" && document.documentElement.dir === "rtl" && !/\p{Script=Arabic}/u.test(s) ? `\u200e${s}` : s);

/** The browser's names for the reader's language, with the digits 0–9 used everywhere in the app. */
const dateLocale = () => (shownLanguage() === "en" ? "en-IN" : `${shownLanguage()}-u-nu-latn`);

/** Names of the twelve months as they stand in a date of a language: "24 டிச. 2026", "24 dic 2026". */
const monthNames = new Map<string, string[]>();
function monthName(month: string, style: "short" | "long"): string {
  const locale = dateLocale(), key = `${locale} ${style}`;
  let names = monthNames.get(key);
  if (!names) {
    const f = new Intl.DateTimeFormat(locale, { timeZone: "UTC", day: "numeric", month: style, year: "numeric" });
    names = Array.from({ length: 12 }, (_, i) => f.formatToParts(Date.UTC(2026, i, 1)).find((x) => x.type === "month")?.value ?? "");
    monthNames.set(key, names);
  }
  return names[Number(month) - 1];
}
/**
 * A date with the month in words. The order of the parts is set here, not by the browser, so that a date looks like the ones in the
 * texts the server writes: "24 டிச. 2026", "24. Dez. 2026", "2026年12月24日". Its parts stay on one line in a narrow table; English keeps
 * plain spaces, because Excel reads "24 Dec 2026" as a date when a table is copied.
 */
function inWords(day: string, month: string, year: string, style: "short" | "long" = "short"): string {
  const code = shownLanguage();
  const parts = code === "zh" ? [year, "年", month, "月", day, day && "日"] : [day && code === "de" ? `${day}.` : day, monthName(month, style), year];
  return parts.filter(Boolean).join(code === "en" ? " " : code === "zh" ? "\u2060" : "\u00a0");
}

function dayParts(d: Date, zone: string) {
  const parts = new Intl.DateTimeFormat("en-GB", { timeZone: zone, day: "2-digit", month: "2-digit", year: "numeric" }).formatToParts(d);
  return (t: string) => parts.find((x) => x.type === t)?.value ?? "";
}

/** Day, month and year in the chosen order. `zone` is UTC for plain dates (they are calendar days, not instants). */
function formatDay(d: Date, zone: string): string {
  const p = dayParts(d, zone);
  switch (display.dateFormat) {
    case "DayMonthYearSlash": return `${p("day")}/${p("month")}/${p("year")}`;
    case "MonthDayYearSlash": return `${p("month")}/${p("day")}/${p("year")}`;
    case "IsoDate": return `${p("year")}-${p("month")}-${p("day")}`;
    default: return inWords(p("day"), p("month"), p("year"));
  }
}

/** Amount with Indian digit grouping, e.g. 12,34,567.89. */
export const money = (n: number | null | undefined) => (n === null || n === undefined ? "" : inr.format(n));
/** Blank for zero — keeps debit/credit columns readable. */
export const moneyOrBlank = (n: number) => (n === 0 ? "" : inr.format(n));
export const moneyCompact = (n: number) => `₹${compact.format(n)}`;
/** The same for a quantity, without the rupee sign. */
export const qtyCompact = (n: number) => compact.format(n);

export const date = (iso: string | null | undefined) => {
  if (!iso) return "";
  return ltr(iso.length === 10 ? formatDay(new Date(`${iso}T00:00:00Z`), "UTC") : formatDay(new Date(iso), display.timeZone));
};
/** A moment in time, shown in the company's time zone. */
export const dateTime = (iso: string | null | undefined) => {
  if (!iso) return "";
  const d = new Date(iso);
  if (shownLanguage() === "en" && display.dateFormat === "DayMonthNameYear")
    return ltr(d.toLocaleString("en-IN", { timeZone: display.timeZone, dateStyle: "medium", timeStyle: "short" }));
  const time = d.toLocaleTimeString(dateLocale(), { timeZone: display.timeZone, hour: "2-digit", minute: "2-digit" });
  return ltr([formatDay(d, display.timeZone), time].join({ zh: " ", ar: "، " }[shownLanguage()] ?? ", "));
};
/** The month of a yyyy-mm… value: "December 2026". */
export const monthLabel = (iso: string) => inWords("", iso.slice(5, 7), iso.slice(0, 4), "long");
/** The same where there is little room: "Dec 26". The API names the months of its charts in this way, in English. */
export const monthShort = (month: string) => {
  const named = "JanFebMarAprMayJunJulAugSepOctNovDec".indexOf(month.slice(0, 3)) / 3;
  if (named >= 0 && shownLanguage() === "en") return month;
  return named >= 0 ? inWords("", String(named + 1).padStart(2, "0"), month.slice(4)) : inWords("", month.slice(5, 7), month.slice(2, 4));
};
/** A day of a week that is already known: "Thu, 24 Dec". */
export const weekDay = (iso: string) => new Date(`${iso}T00:00:00Z`).toLocaleDateString(dateLocale(), { weekday: "short", day: "numeric", month: "short", timeZone: "UTC" });

/** The day now by the company's clock (Administration → Localization), as the server takes it, whatever the user's device says. */
export const todayIso = () => {
  const p = dayParts(new Date(), display.timeZone);
  return `${p("year")}-${p("month")}-${p("day")}`;
};
/** The day `n` days after (or, when negative, before) a yyyy-mm-dd day. */
export function addDays(iso: string, n: number) {
  const d = new Date(`${iso}T00:00:00Z`);
  d.setUTCDate(d.getUTCDate() + n);
  return d.toISOString().slice(0, 10);
}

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
  PartiallyReceived: "Partly received",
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
  SupplierDebitNote: "Purchase return", LandedCost: "Landed cost", ProductionIssue: "Production issue", ProductionReceipt: "Production receipt",
  JobWorkDispatch: "Job work dispatch", JobWorkReceipt: "Job work receipt", PosCogs: "POS sale",
};
/** What a journal was posted by: the API's sourceType values. */
export const JOURNAL_SOURCE_LABEL: Record<string, string> = {
  ManualJournal: "Manual journal", TallyImport: "Tally import", YearEndClosing: "Year-end closing", ContraVoucher: "Contra voucher", TdsChallan: "TDS challan", AssetTransaction: "Asset transaction",
  DepreciationRun: "Depreciation run", GoodsReceipt: "Goods receipt", SupplierInvoice: "Supplier invoice", SupplierDebitNote: "Supplier debit note", SupplierPayment: "Supplier payment",
  LandedCost: "Landed cost", Delivery: "Delivery", SalesInvoice: "Sales invoice", PosCogs: "POS cost of goods sold", CustomerNote: "Customer credit / debit note", CustomerReceipt: "Customer receipt",
  CustomerRefund: "Customer refund", StockAdjustment: "Stock adjustment", StockTransfer: "Stock transfer", ProductionIssue: "Production issue", ProductionReceipt: "Production receipt",
  JobWorkDispatch: "Job work dispatch", JobWorkReceipt: "Job work receipt", PayrollRun: "Payroll run", SalaryPayment: "Salary payment", EmployeeAdvance: "Employee advance",
  ProvisionRun: "Provision run", FinalSettlement: "Final settlement", FinalSettlementPayment: "Final settlement payment",
  ForexGainLoss: "Forex gain / loss",
};
export const ADJUSTMENT_KIND_LABEL: Record<string, string> = { Opening: "Opening stock", Receipt: "Stock receipt", Issue: "Stock issue", Count: "Physical count" };

/** "InProgress" → "In progress": the readable form of a name the API sends, for lists that have no label map of their own. */
export const words = (s: string) => s.replace(/([a-z])([A-Z])/g, (_, a: string, b: string) => `${a} ${b.toLowerCase()}`);
