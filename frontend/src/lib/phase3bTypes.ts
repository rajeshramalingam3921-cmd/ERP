/** Ph3-B types: CRM contacts and activities, project allocation, ECRs and designs, HIRA, safety training, dispatch board, freight cost. */

export type AccountRow = { customerId: string; code: string; name: string; contacts: number; primaryContact: string | null; lastActivityAt: string | null;
  openFollowUps: number; overdueFollowUps: number; nextFollowUp: string | null };
export type Contact = { id: string; customerId: string; customerCode: string; customerName: string; name: string; designation: string | null; email: string | null;
  phone: string | null; isPrimary: boolean; isActive: boolean; notes: string | null; createdAt: string };
export type ActivityKind = "Call" | "Meeting" | "Visit" | "Email" | "Demo" | "Other";
export const ACTIVITY_KINDS: ActivityKind[] = ["Call", "Meeting", "Visit", "Email", "Demo", "Other"];
export type Activity = { id: string; customerId: string; customerCode: string; customerName: string; contactId: string | null; contactName: string | null;
  kind: ActivityKind; activityAt: string; subject: string; notes: string | null; followUpOn: string | null; followUpDone: boolean; followUpDoneAt: string | null;
  followUpOutcome: string | null; overdue: boolean; createdAt: string };

export type Allocation = { id: string; projectId: string; projectCode: string; projectName: string; employeeId: string; employeeCode: string; employeeName: string;
  role: string | null; fromDate: string; toDate: string; percent: number; notes: string | null; isCancelled: boolean; cancelReason: string | null; createdAt: string };
export type ResourceLoad = { from: string; to: string; explanation: string;
  people: { employeeId: string; employeeCode: string; employeeName: string; peakPercent: number; projects: number; allocations: Allocation[] }[] };

export type EcrStatus = "Draft" | "Submitted" | "Accepted" | "Rejected" | "Cancelled";
export type Ecr = { id: string; number: string | null; branchId: string; itemId: string; itemCode: string; itemName: string; bomId: string | null; bomCode: string | null;
  title: string; problem: string; proposedChange: string | null; priority: "Normal" | "Urgent"; status: EcrStatus; submittedBy: string | null; submittedAt: string | null;
  decidedBy: string | null; decidedAt: string | null; decisionNote: string | null; engineeringChangeId: string | null; engineeringChangeNumber: string | null;
  engineeringChangeStatus: string | null; createdAt: string };
export type DesignStatus = "InDesign" | "UnderReview" | "Released" | "Obsolete";
export type Design = { id: string; itemId: string; itemCode: string; itemName: string; revision: number; title: string; specification: string | null; status: DesignStatus;
  documents: { id: string; docNumber: string; title: string; currentVersionNo: number; status: string }[]; submittedBy: string | null; submittedAt: string | null;
  releasedBy: string | null; releasedAt: string | null; reviewNote: string | null; createdAt: string };

export type RiskStatus = "Draft" | "Submitted" | "Approved" | "Superseded" | "Cancelled";
export type RiskBand = "Low" | "Medium" | "High" | "VeryHigh";
export type RiskLine = { id: string; lineNo: number; hazard: string; consequence: string | null; existingControls: string | null; likelihood: number; severity: number;
  rating: number; band: RiskBand; additionalControls: string | null; residualLikelihood: number | null; residualSeverity: number | null; residualRating: number | null;
  residualBand: RiskBand | null; owner: string | null; targetDate: string | null };
export type RiskAssessment = { id: string; number: string | null; branchId: string; activity: string; area: string | null; team: string | null; assessedOn: string;
  reviewDue: string | null; reviewOverdue: boolean; status: RiskStatus; highestRating: number; highestBand: RiskBand; highRiskLines: number; submittedBy: string | null;
  approvedBy: string | null; approvedAt: string | null; returnReason: string | null; cancelReason: string | null; revisionOfId: string | null; createdAt: string; lines: RiskLine[] };
export const BAND_TONE: Record<RiskBand, "good" | "info" | "warn" | "bad"> = { Low: "good", Medium: "info", High: "warn", VeryHigh: "bad" };
export const BAND_LABEL: Record<RiskBand, string> = { Low: "Low", Medium: "Medium", High: "High", VeryHigh: "Very high" };

export type SafetyTraining = { asOf: string; employees: number; explanation: string;
  courses: { courseId: string; code: string; name: string; validityMonths: number | null; valid: number; expiring: number; expired: number; notTrained: number; compliancePercent: number | null }[];
  gaps: { employeeId: string; employeeCode: string; employeeName: string; courseId: string; courseCode: string; state: "Expired" | "NotTrained" | "Expiring"; expiresOn: string | null }[] };

export type DispatchBoard = { today: string; explanation: string;
  awaitingShipment: { id: string; number: string | null; branchId: string; deliveryDate: string; ageDays: number; customerName: string; shippingAddress: string | null }[];
  shipments: { id: string; number: string | null; branchId: string; carrierName: string; plannedDate: string; expectedDeliveryDate: string; status: "Planned" | "InTransit";
    vehicleNumber: string | null; deliveries: number; freightAmount: number; onTrip: boolean; late: boolean }[];
  trips: { id: string; number: string; branchId: string; vehicle: string | null; driverName: string | null; plannedDate: string; status: "Planned" | "Dispatched";
    origin: string; destination: string; shipments: number }[] };

export type FreightCost = { from: string; to: string; freight: number; fuel: number; tollAndOther: number; total: number; explanation: string;
  months: { month: string; freight: number; fuel: number; tollAndOther: number; total: number; shipments: number; trips: number }[];
  carriers: { carrierId: string; carrierName: string; mode: string; shipments: number; freight: number; freightPerShipment: number | null }[];
  vehicles: { vehicleId: string | null; vehicle: string; trips: number; fuel: number; tollAndOther: number; distanceKm: number | null; costPerKm: number | null }[] };
