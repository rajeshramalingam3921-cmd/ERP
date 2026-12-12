// Types for supplier debit notes, supplier quotations, contra vouchers and customer refunds (mirror the API views).
import type { DocAudit } from "./types";

export const DEBIT_NOTE_REASONS = ["PurchaseReturn", "PriceAdjustment", "Shortage", "Other"] as const;
export const DEBIT_NOTE_REASON_LABEL: Record<string, string> = { PurchaseReturn: "Purchase return", PriceAdjustment: "Price adjustment", Shortage: "Shortage", Other: "Other" };
export type DocStatus = "Draft" | "PendingApproval" | "Posted" | "Cancelled";

export type SupplierDebitNoteLine = {
  id: string; lineNo: number; supplierInvoiceLineId: string; goodsReceiptLineId: string | null; itemId: string | null; accountId: string; description: string;
  quantity: number; rate: number; taxableAmount: number; gstRate: number; cgst: number; sgst: number; igst: number; costValue: number;
  serialNos?: string[];
};
export type SupplierDebitNote = DocAudit & {
  id: string; number: string | null; branchId: string; supplierId: string; supplierName: string; supplierInvoiceId: string; invoiceNumber: string | null;
  supplierInvoiceNumber: string; noteDate: string; reason: (typeof DEBIT_NOTE_REASONS)[number]; reasonText: string | null; status: DocStatus; isInterState: boolean;
  taxableAmount: number; cgst: number; sgst: number; igst: number; totalAmount: number; tdsAmount: number; payableAmount: number; warehouseId: string | null;
  warehouseCode: string | null; journalId: string | null; notes: string | null; lines: SupplierDebitNoteLine[];
};

export type QuotationStatus = "Received" | "Selected" | "NotSelected" | "Cancelled";
export const QUOTATION_STATUS: Record<string, { label: string; tone: "neutral" | "good" | "warn" | "bad" | "info" }> = {
  Received: { label: "Received", tone: "info" }, Selected: { label: "Selected", tone: "good" }, NotSelected: { label: "Not selected", tone: "neutral" }, Cancelled: { label: "Cancelled", tone: "bad" },
};
export type SupplierQuotationLine = {
  id: string; lineNo: number; requisitionLineId: string; itemId: string | null; accountId: string | null; description: string; quantity: number; uom: string;
  rate: number; gstRate: number; taxableAmount: number; taxAmount: number; deliveryDays: number;
};
export type SupplierQuotation = {
  id: string; number: string | null; branchId: string; requisitionId: string; requisitionNumber: string | null; supplierId: string; supplierName: string;
  quotationDate: string; validUntil: string; isExpired: boolean; supplierReference: string | null; status: QuotationStatus; isInterState: boolean;
  taxableAmount: number; taxAmount: number; totalAmount: number; terms: string | null; notes: string | null; purchaseOrderId: string | null;
  purchaseOrderNumber: string | null; createdBy: string | null; createdAt: string; lines: SupplierQuotationLine[];
};
export type QuotationComparisonColumn = {
  quotationId: string; number: string | null; supplierId: string; supplierName: string; quotationDate: string; validUntil: string; isExpired: boolean;
  status: QuotationStatus; taxableAmount: number; taxAmount: number; totalAmount: number; linesQuoted: number; coversAllLines: boolean; maxDeliveryDays: number;
  isLowestTotal: boolean;
};
export type QuotationComparisonCell = {
  quotationId: string; lineId: string; quantity: number; rate: number; gstRate: number; taxableAmount: number; taxAmount: number; deliveryDays: number; isLowest: boolean;
};
export type QuotationComparison = {
  requisitionId: string; requisitionNumber: string | null; asOf: string; quotations: QuotationComparisonColumn[];
  rows: { requisitionLineId: string; lineNo: number; description: string; quantity: number; uom: string; estimatedRate: number; lowestRate: number | null; cells: QuotationComparisonCell[] }[];
};

export const CONTRA_KIND_LABEL: Record<string, string> = { CashDeposit: "Cash deposit", CashWithdrawal: "Cash withdrawal", BankTransfer: "Bank transfer", CashTransfer: "Cash transfer" };
export type ContraVoucher = {
  id: string; number: string | null; branchId: string; voucherDate: string; kind: keyof typeof CONTRA_KIND_LABEL; fromAccountId: string; fromAccountName: string;
  toAccountId: string; toAccountName: string; amount: number; reference: string | null; notes: string | null; status: DocStatus; journalId: string | null;
  rejectionReason: string | null; createdBy: string | null; createdAt: string; submittedBy: string | null; approvedBy: string | null; approvedAt: string | null;
};

export type CustomerRefund = {
  id: string; number: string | null; branchId: string; customerId: string; customerName: string; refundDate: string; source: "Receipt" | "CreditNote";
  customerReceiptId: string | null; customerNoteId: string | null; sourceNumber: string | null; paidFromAccountId: string; amount: number;
  mode: string; reference: string | null; status: DocStatus; journalId: string | null; notes: string | null; rejectionReason: string | null;
  createdBy: string | null; createdAt: string; submittedBy: string | null; approvedBy: string | null; approvedAt: string | null;
};
export type RefundableSource = { source: "Receipt" | "CreditNote"; id: string; number: string | null; date: string; amount: number; available: number };
export type Refundable = { customerId: string; creditBalance: number; pendingRefunds: number; refundable: number; sources: RefundableSource[] };
