// Sales enquiries (5.2), quality complaints (8.9) and maintenance requests (9.2): shapes returned by the API.
import type { Quotation } from "./types";

export type EnquiryStatus = "Open" | "Quoted" | "Lost" | "Cancelled";
export const ENQUIRY_SOURCES = ["Phone", "Email", "Visit", "Website", "Tender", "Other"] as const;

export type SalesEnquiryLine = { id: string; lineNo: number; itemId: string | null; itemCode: string | null; description: string; quantity: number; uom: string; targetRate: number | null };
export type SalesEnquiry = {
  id: string; number: string | null; branchId: string; enquiryDate: string; customerId: string | null; customerName: string | null; prospectName: string | null;
  contactName: string | null; contactPhone: string | null; contactEmail: string | null; source: string; subject: string; requiredBy: string | null;
  salespersonId: string | null; salespersonName: string | null; status: EnquiryStatus; quotationId: string | null; quotationNumber: string | null;
  quotationStatus: string | null; quotationTotal: number | null; closeReason: string | null; notes: string | null; overdue: boolean; createdAt: string;
  lines: SalesEnquiryLine[];
};
export type SalesEnquiryList = { summary: { open: number; overdue: number; quoted: number; lost: number }; rows: SalesEnquiry[] };
export type EnquiryQuoteResult = { enquiry: SalesEnquiry; quotation: Quotation };

export type ComplaintParty = "Customer" | "Supplier";
export type ComplaintStatus = "Open" | "Investigating" | "Resolved" | "Cancelled";
export type Severity = "Minor" | "Major" | "Critical";
export type QualityComplaint = {
  id: string; number: string | null; branchId: string; party: ComplaintParty; customerId: string | null; supplierId: string | null; partyName: string | null;
  itemId: string | null; itemCode: string | null; itemName: string | null; reference: string | null; receivedDate: string; title: string; description: string | null;
  severity: Severity; quantityAffected: number | null; status: ComplaintStatus; rootCause: string | null; nonConformanceId: string | null; ncrNumber: string | null;
  ncrStatus: string | null; resolution: string | null; resolvedDate: string | null; cancelReason: string | null; daysOpen: number; createdAt: string;
};
export type QualityComplaintList = {
  summary: { open: number; investigating: number; critical: number; resolvedInRange: number; averageDaysToResolve: number | null };
  rows: QualityComplaint[];
};
export type PartyChoice = { id: string; code: string; name: string };
export type ComplaintParties = { customers: PartyChoice[]; suppliers: PartyChoice[] };

export type MaintenancePriority = "Low" | "Normal" | "High" | "Urgent";
export type MaintenanceRequestStatus = "Requested" | "Approved" | "Rejected" | "Cancelled";
export type MaintenanceRequest = {
  id: string; number: string | null; branchId: string; equipmentId: string; equipmentCode: string; equipmentName: string; problem: string;
  priority: MaintenancePriority; stoppedAt: string | null; requestedDate: string; status: MaintenanceRequestStatus; requestedBy: string | null;
  requestedByName: string | null; workOrderId: string | null; workOrderNumber: string | null; workOrderStatus: string | null; decisionNote: string | null;
  decidedByName: string | null; decidedAt: string | null; createdAt: string; mine: boolean; canCancel: boolean; canDecide: boolean;
};
export type MaintenanceRequestList = { allRequests: boolean; summary: { waiting: number; stopped: number; approved30: number; rejected30: number }; rows: MaintenanceRequest[] };
export type RequestEquipment = { id: string; code: string; name: string; location: string | null };
