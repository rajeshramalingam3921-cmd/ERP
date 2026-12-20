// Environment, health and safety (EHS) API types.

export type IncidentKind = "Injury" | "NearMiss" | "PropertyDamage" | "Environmental" | "Fire" | "Other";
export type IncidentSeverity = "Minor" | "Moderate" | "Major" | "Fatal";
export type IncidentStatus = "Reported" | "UnderInvestigation" | "Closed" | "Cancelled";
export type EhsActionSource = "Incident" | "Inspection" | "Environmental";
export type EhsActionStatus = "Open" | "Done" | "Cancelled";
export type PermitKind = "HotWork" | "ConfinedSpace" | "WorkAtHeight" | "Electrical" | "Excavation" | "General";
export type PermitStatus = "Draft" | "Requested" | "Approved" | "Closed" | "Rejected" | "Cancelled";
export type SafetyInspectionStatus = "Draft" | "Completed" | "Cancelled";
export type ChecklistResult = "Pass" | "Fail" | "NotApplicable";
export type EnvironmentalCategory = "Air" | "Water" | "Noise" | "Waste" | "Energy" | "Other";

export const INCIDENT_KIND_LABEL: Record<IncidentKind, string> = {
  Injury: "Injury", NearMiss: "Near miss", PropertyDamage: "Property damage", Environmental: "Environmental (spill, release)", Fire: "Fire", Other: "Other",
};
export const PERMIT_KIND_LABEL: Record<PermitKind, string> = {
  HotWork: "Hot work", ConfinedSpace: "Confined space", WorkAtHeight: "Work at height", Electrical: "Electrical", Excavation: "Excavation", General: "General",
};
export const RESULT_LABEL: Record<ChecklistResult, string> = { Pass: "Pass", Fail: "Fail", NotApplicable: "N/A" };

export type EhsAction = {
  id: string; branchId: string; source: EhsActionSource; sourceId: string; sourceNumber: string | null; description: string; owner: string | null;
  dueDate: string | null; status: EhsActionStatus; overdue: boolean; outcome: string | null; completedAt: string | null; createdAt: string;
};

export type Incident = {
  id: string; number: string; branchId: string; kind: IncidentKind; severity: IncidentSeverity; status: IncidentStatus; occurredAt: string;
  reportedDate: string; title: string; description: string | null; location: string | null; immediateAction: string | null;
  employeeId: string | null; employeeName: string | null; equipmentId: string | null; equipmentName: string | null; injuryNature: string | null;
  bodyPart: string | null; lostTime: boolean; lostDays: number; reportable: boolean; authorityReference: string | null; rootCause: string | null;
  investigationStartedAt: string | null; closureNote: string | null; closedAt: string | null; cancelReason: string | null; createdAt: string;
  openActions: number; actions: EhsAction[];
};

export type Permit = {
  id: string; number: string | null; branchId: string; kind: PermitKind; status: PermitStatus; phase: string; location: string;
  equipmentId: string | null; equipmentName: string | null; workOrderId: string | null; workOrderNumber: string | null; description: string;
  hazards: string | null; precautions: string | null; workers: string | null; validFrom: string; validTo: string; requestedBy: string | null;
  requestedAt: string | null; approvedBy: string | null; approvedAt: string | null; approvalNote: string | null; rejectReason: string | null;
  closedAt: string | null; closureNote: string | null; cancelReason: string | null; createdBy: string | null; createdAt: string;
};

export type Checklist = { id: string; code: string; name: string; isActive: boolean; items: string[] };
export type SafetyInspectionItem = { lineNo: number; text: string; result: ChecklistResult | null; remarks: string | null; actionId: string | null };
export type SafetyInspection = {
  id: string; number: string; branchId: string; checklistId: string; checklistName: string; inspectionDate: string; area: string;
  inspector: string | null; status: SafetyInspectionStatus; notes: string | null; passed: number; failed: number; notApplicable: number;
  pending: number; score: number | null; completedAt: string | null; cancelReason: string | null; createdAt: string; items: SafetyInspectionItem[];
};

export type EnvParameter = {
  id: string; branchId: string; code: string; name: string; category: EnvironmentalCategory; unit: string; lowerLimit: number | null;
  upperLimit: number | null; isActive: boolean; notes: string | null; lastValue: number | null; lastReadingDate: string | null; lastExceeded: boolean | null;
};
export type EnvReading = {
  id: string; branchId: string; parameterId: string; parameterCode: string; parameterName: string; unit: string; readingDate: string; value: number;
  lowerLimit: number | null; upperLimit: number | null; exceeded: boolean; location: string | null; reference: string | null; notes: string | null;
  actionId: string | null; cancelled: boolean; cancelReason: string | null; source: string; createdAt: string;
};

export type EhsLookups = {
  employees: { id: string; code: string; name: string; branchId: string }[];
  equipment: { id: string; code: string; name: string; branchId: string }[];
  workOrders: { id: string; number: string | null; equipmentId: string; branchId: string; status: string }[];
};

export type EhsSummary = {
  from: string; to: string; branchId: string | null; incidents: number; byKind: { key: string; count: number }[]; bySeverity: { key: string; count: number }[];
  injuries: number; lostTimeInjuries: number; lostDays: number; nearMisses: number; reportable: number; openIncidents: number; hoursWorked: number | null;
  ltifr: number | null; severityRate: number | null; openActions: number; overdueActions: number; permitsIssued: number; permitsActive: number;
  permitsExpiredNotClosed: number; inspectionsCompleted: number; averageInspectionScore: number | null; readings: number; exceedances: number;
  exceedancesWithoutAction: number;
};

/** A `datetime-local` value (local time, no zone) to an ISO instant. */
export const localToIso = (v: string) => new Date(v).toISOString();
/** An ISO instant to a `datetime-local` value in the browser's time zone. */
export const isoToLocal = (iso: string) => { const d = new Date(iso); d.setMinutes(d.getMinutes() - d.getTimezoneOffset()); return d.toISOString().slice(0, 16); };
