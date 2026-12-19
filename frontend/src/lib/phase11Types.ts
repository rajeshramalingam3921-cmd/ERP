export type PosItemLookup = {
  id: string; code: string; barcode: string | null; name: string; uom: string;
  type: "Stock" | "Service"; hsnCode: string | null; gstRate: number; rate: number; onHand: number;
};

export type PosCheckoutResult = {
  invoiceId: string; invoiceNumber: string; receiptId: string; receiptNumber: string;
  customerId: string; customerName: string; taxableAmount: number; cgst: number; sgst: number; igst: number;
  totalAmount: number; amountTendered: number; changeDue: number; cogsAmount: number; cogsJournalId: string | null;
};

export type LeadStage = "New" | "Contacted" | "Qualified" | "Proposal" | "Won" | "Lost";
export type LeadActivity = { id: string; activityAt: string; kind: string; summary: string; nextFollowUp: string | null; loggedBy: string | null };
export type Lead = {
  id: string; code: string; name: string; companyName: string | null; contactName: string | null; email: string | null; phone: string | null;
  stateCode: string | null; gstin: string | null; source: string | null; stage: LeadStage; expectedValue: number; probabilityPercent: number;
  weightedValue: number; expectedCloseDate: string | null; salespersonId: string | null; salespersonName: string | null;
  convertedCustomerId: string | null; lostReason: string | null; notes: string | null; createdAt: string; activities: LeadActivity[];
};
export type PipelineStageSummary = { stage: LeadStage; count: number; expectedValue: number; weightedValue: number };
export type PipelineSummary = { totalLeads: number; openLeads: number; wonLeads: number; totalOpenValue: number; weightedOpenValue: number; byStage: PipelineStageSummary[] };

export type TicketPriority = "Low" | "Medium" | "High" | "Urgent";
export type TicketStatus = "Open" | "InProgress" | "Resolved" | "Closed";
export type ServiceTicket = {
  id: string; number: string; customerId: string; customerName: string; itemId: string | null; itemCode: string | null;
  serialNumber: string | null; subject: string; description: string | null; contractRef: string | null;
  priority: TicketPriority; status: TicketStatus; openedOn: string; dueOn: string | null; resolvedOn: string | null;
  resolutionNotes: string | null; assignedToUserId: string | null; createdAt: string; serviceContractId: string | null;
};

export type OverdueInterestRow = {
  invoiceId: string; invoiceNumber: string; customerId: string; customerName: string;
  invoiceDate: string; dueDate: string; invoiceTotal: number; outstanding: number;
  overdueDays: number; annualRatePercent: number; interestAmount: number;
};
export type OverdueInterestReport = {
  asOf: string; annualRatePercent: number; graceDays: number; totalOutstanding: number; totalInterest: number; rows: OverdueInterestRow[];
};
