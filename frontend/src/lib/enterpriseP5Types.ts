export type Shift = { id: string; code: string; name: string; startTime: string; endTime: string; breakMinutes: number; paidHours: number; overnight: boolean; isActive: boolean };
export type ShiftAssignment = { id: string; employeeId: string; employeeCode: string; employeeName: string; shiftId: string; shiftCode: string; fromDate: string; toDate: string | null };
export type Roster = { from: string; to: string; shifts: Shift[]; employees: { employeeId: string; code: string; name: string; branchId: string; assignments: ShiftAssignment[] }[] };
export type CostRate = { id: string; effectiveFrom: string; ratePerHour: number };
export type TimesheetStatus = "Draft" | "Submitted" | "Approved" | "Rejected";
export const TS_TONE = { Draft: "neutral", Submitted: "info", Approved: "good", Rejected: "bad" } as const;
export type TimesheetEntry = { id: string; lineNo: number; workDate: string; projectId: string | null; projectCode: string | null; wbsElementId: string | null; wbsCode: string | null;
  hours: number; description: string | null };
export type Timesheet = {
  id: string; employeeId: string; employeeCode: string; employeeName: string; branchId: string; weekStart: string; status: TimesheetStatus; totalHours: number; projectHours: number;
  submittedBy: string | null; submittedAt: string | null; decidedBy: string | null; decidedAt: string | null; decisionNote: string | null; entries: TimesheetEntry[];
};
export type BookableProject = { id: string; code: string; name: string; wbs: { id: string; code: string; name: string }[] };
export type Course = { id: string; code: string; name: string; validityMonths: number | null; isActive: boolean; notes: string | null; trained: number; isSafety: boolean };
export type TrainingState = "Valid" | "Expiring" | "Expired" | "Failed" | "Voided";
export const TRAINING_TONE = { Valid: "good", Expiring: "warn", Expired: "bad", Failed: "bad", Voided: "neutral" } as const;
export type TrainingRecord = {
  id: string; employeeId: string; employeeCode: string; employeeName: string; courseId: string; courseCode: string; courseName: string; completedOn: string; passed: boolean;
  expiresOn: string | null; trainer: string | null; certificateNo: string | null; notes: string | null; isVoided: boolean; voidReason: string | null; state: TrainingState;
};
export type WbsRow = { id: string; code: string; name: string; parentId: string | null; level: number; isActive: boolean; budgetHours: number; budgetCost: number;
  ownHours: number; totalHours: number; totalBudgetHours: number; totalBudgetCost: number; totalLabourCost: number | null; hoursUsedPercent: number | null };
export type WbsReport = { projectId: string; projectCode: string; projectName: string; elements: WbsRow[]; unassignedHours: number; projectHours: number;
  projectLabourCost: number | null; uncostedHours: number; costVisible: boolean; pendingHours: number; method: string };

/** Monday of the week holding the date (ISO yyyy-mm-dd, UTC arithmetic). */
export function mondayOf(iso: string) {
  const d = new Date(`${iso}T00:00:00Z`);
  d.setUTCDate(d.getUTCDate() - ((d.getUTCDay() + 6) % 7));
  return d.toISOString().slice(0, 10);
}
export function addDays(iso: string, n: number) {
  const d = new Date(`${iso}T00:00:00Z`);
  d.setUTCDate(d.getUTCDate() + n);
  return d.toISOString().slice(0, 10);
}
export const hhmm = (t: string) => t.slice(0, 5);

export type ForecastMethod = "MovingAverage3" | "LinearTrend";
export type PlanningProfile = { itemId: string; leadTimeDays: number; safetyMethod: "Fixed" | "DaysOfDemand"; safetyQuantity: number; safetyDays: number; notes: string | null };
export type DemandRow = {
  itemId: string; code: string; name: string; unit: string; history: { month: string; quantity: number }[]; forecast: { month: string; quantity: number }[];
  averageDaily: number; onHand: number; openPurchase: number; monthsOfCover: number | null; profile: PlanningProfile | null; safetyStock: number | null;
  reorderPoint: number | null; currentReorderLevel: number; belowReorderPoint: boolean;
};
export type DemandReport = { asOf: string; historyMonths: number; horizonMonths: number; method: ForecastMethod; items: DemandRow[]; explanation: string };
export type LeadTimeRow = { supplierId: string; supplierName: string; itemId: string; itemCode: string; itemName: string; receipts: number; averageDays: number; minDays: number;
  maxDays: number; lastDays: number; onTimeReceipts: number | null; withExpectedDate: number; onTimePercent: number | null; plannedLeadDays: number | null; slowerThanPlanned: boolean };
export type LeadTimeReport = { from: string; to: string; rows: LeadTimeRow[]; explanation: string };
export const monthShort = (iso: string) => new Date(`${iso}T00:00:00Z`).toLocaleDateString("en-IN", { month: "short", year: "2-digit", timeZone: "UTC" });

export type EcoStatus = "Draft" | "Submitted" | "Approved" | "Rejected" | "Implemented" | "Cancelled";
export const ECO_STATUS: Record<EcoStatus, { label: string; tone: "neutral" | "info" | "good" | "warn" | "bad" }> = {
  Draft: { label: "Draft", tone: "neutral" }, Submitted: { label: "Awaiting approval", tone: "warn" }, Approved: { label: "Approved", tone: "info" },
  Rejected: { label: "Rejected", tone: "bad" }, Implemented: { label: "Implemented", tone: "good" }, Cancelled: { label: "Cancelled", tone: "neutral" },
};
export type EcoLine = { id: string; lineNo: number; componentItemId: string; componentCode: string; componentName: string; quantity: number; scrapPercent: number; notes: string | null };
export type EcoDiff = { componentItemId: string; componentCode: string; componentName: string; change: "Added" | "Removed" | "Changed" | "Same";
  currentQuantity: number | null; proposedQuantity: number | null; currentScrap: number | null; proposedScrap: number | null };
export type Eco = {
  id: string; number: string | null; branchId: string; bomId: string; bomCode: string; finishedCode: string; baseRevision: number; currentBomRevision: number; stale: boolean;
  title: string; reason: string; priority: "Normal" | "Urgent"; effectiveDate: string; currentOutputQuantity: number; proposedOutputQuantity: number; status: EcoStatus;
  submittedBy: string | null; submittedAt: string | null; decidedBy: string | null; decidedAt: string | null; decisionNote: string | null; implementedAt: string | null;
  resultingRevision: number | null; createdAt: string; lines: EcoLine[]; diff: EcoDiff[];
};
export type BomRevisionLine = { lineNo: number; componentItemId: string; componentCode: string; componentName: string; quantity: number; scrapPercent: number };
export type BomRevision = { revision: number; current: boolean; outputQuantity: number; supersededBy: string | null; engineeringChangeId: string | null; supersededAt: string | null;
  lines: BomRevisionLine[] };
export type BomVersions = { bomId: string; bomCode: string; revision: number; changeControlled: boolean; versions: BomRevision[] };

export type TransportMode = "Road" | "Rail" | "Air" | "Sea" | "Courier";
export type Carrier = { id: string; code: string; name: string; mode: TransportMode; gstin: string | null; phone: string | null; isActive: boolean };
export type ShipmentStatus = "Planned" | "InTransit" | "Delivered" | "Cancelled";
export const SHIPMENT_STATUS: Record<ShipmentStatus, { label: string; tone: "neutral" | "info" | "good" | "warn" | "bad" }> = {
  Planned: { label: "Planned", tone: "neutral" }, InTransit: { label: "In transit", tone: "info" }, Delivered: { label: "Delivered", tone: "good" },
  Cancelled: { label: "Cancelled", tone: "neutral" },
};
export type ShipmentDelivery = { deliveryId: string; number: string | null; deliveryDate: string; customerName: string; status: string; shippingAddress: string | null };
export type Shipment = {
  id: string; number: string | null; branchId: string; carrierId: string; carrierName: string; mode: TransportMode; plannedDate: string; expectedDeliveryDate: string;
  vehicleNumber: string | null; driverName: string | null; driverPhone: string | null; lrNumber: string | null; freightAmount: number; freightTerms: "Paid" | "ToPay";
  status: ShipmentStatus; dispatchedAt: string | null; deliveredOn: string | null; podReceivedBy: string | null; podNote: string | null; cancelReason: string | null;
  notes: string | null; late: boolean; deliveries: ShipmentDelivery[];
};
export type OpenDelivery = { id: string; number: string | null; branchId: string; deliveryDate: string; customerName: string; shippingAddress: string | null };
export type CarrierPerformance = { carrierId: string; carrierName: string; mode: TransportMode; shipments: number; delivered: number; onTime: number;
  onTimePercent: number | null; averageTransitDays: number | null; freight: number; deliveries: number; freightPerDelivery: number | null };
export type TransportReport = { from: string; to: string; carriers: CarrierPerformance[]; inTransit: number; lateInTransit: number; freight: number; explanation: string };

export type ServiceContractKind = "Warranty" | "Amc" | "ComprehensiveAmc";
export const CONTRACT_KIND: Record<ServiceContractKind, string> = { Warranty: "Warranty", Amc: "AMC (labour)", ComprehensiveAmc: "Comprehensive AMC" };
export type ServiceContractState = "Draft" | "Upcoming" | "Active" | "Expiring" | "Expired" | "Cancelled";
export const CONTRACT_STATE: Record<ServiceContractState, "neutral" | "info" | "good" | "warn" | "bad"> = {
  Draft: "neutral", Upcoming: "info", Active: "good", Expiring: "warn", Expired: "bad", Cancelled: "neutral",
};
export type ServiceContract = {
  id: string; number: string | null; branchId: string; customerId: string; customerName: string; kind: ServiceContractKind; startDate: string; endDate: string;
  contractValue: number; visitsIncluded: number | null; visitsUsed: number; visitsLeft: number | null; responseHours: number | null;
  status: "Draft" | "Active" | "Cancelled"; state: ServiceContractState; daysToExpiry: number; activatedAt: string | null; cancelReason: string | null;
  renewedFromId: string | null; renewedFromNumber: string | null; renewedById: string | null; renewedByNumber: string | null; notes: string | null; createdAt: string;
  items: { itemId: string; itemCode: string; itemName: string; serialNumber: string | null }[];
};
