// Enterprise upgrade, Phase 4: shop floor, quality and maintenance.
export const DOWNTIME_REASONS = ["Breakdown", "Changeover", "MaterialShortage", "QualityIssue", "NoOperator", "PlannedMaintenance", "PowerFailure", "Other"] as const;
export type DowntimeReason = (typeof DOWNTIME_REASONS)[number];
export const DOWNTIME_LABEL: Record<DowntimeReason, string> = {
  Breakdown: "Breakdown", Changeover: "Changeover", MaterialShortage: "Material shortage", QualityIssue: "Quality issue", NoOperator: "No operator",
  PlannedMaintenance: "Planned maintenance", PowerFailure: "Power failure", Other: "Other",
};
export type WorkCentre = { id: string; code: string; name: string; branchId: string | null; costRatePerHour: number; capacityHoursPerDay: number; isActive: boolean; notes: string | null };
export type RoutingOperation = { id: string; sequence: number; workCentreId: string; workCentreCode: string; workCentreName: string; description: string; setupMinutes: number; runMinutesPerUnit: number };
export type Routing = { bomId: string; bomCode: string; finishedItemCode: string; operations: RoutingOperation[]; standardMinutesPerUnit: number };
export type Confirmation = {
  id: string; productionOrderId: string; orderNumber: string | null; routingOperationId: string | null; operationSequence: number | null; workCentreId: string; workCentreCode: string;
  confirmationDate: string; shift: string | null; operator: string | null; goodQuantity: number; scrapQuantity: number; reworkQuantity: number;
  setupMinutes: number; runMinutes: number; downtimeMinutes: number; downtimeReason: DowntimeReason | null; notes: string | null; isCancelled: boolean; cancelReason: string | null; createdAt: string;
};
export type VarianceReport = {
  productionOrderId: string; orderNumber: string | null; status: string; plannedQuantity: number; completedQuantity: number; orderScrapQuantity: number;
  confirmedGood: number; confirmedScrap: number; confirmedRework: number; scrapPercent: number | null;
  operations: { sequence: number | null; description: string; workCentreCode: string; goodQuantity: number; scrapQuantity: number; reworkQuantity: number;
    standardMinutes: number; actualMinutes: number; varianceMinutes: number; standardCost: number; actualCost: number; downtimeMinutes: number }[];
  materials: { itemCode: string; itemName: string; plannedQuantity: number; issuedQuantity: number; varianceQuantity: number; issuedCost: number }[];
  standardConversionCost: number; actualConversionCost: number; actualMaterialCost: number; method: string;
};
export type DowntimeByReason = { reason: DowntimeReason; minutes: number; events: number };
export type ShopFloorReport = {
  from: string; to: string; dataSource: string; method: string; downtime: DowntimeByReason[]; recent: Confirmation[];
  workCentres: { workCentreId: string; code: string; name: string; capacityMinutes: number; setupMinutes: number; runMinutes: number; downtimeMinutes: number;
    goodQuantity: number; scrapQuantity: number; reworkQuantity: number; confirmations: number; utilisationPercent: number | null; availabilityPercent: number | null;
    performancePercent: number | null; qualityPercent: number | null; oeePercent: number | null; downtime: DowntimeByReason[] }[];
};
export const pct = (n: number | null | undefined) => (n === null || n === undefined ? "—" : `${n.toFixed(1)}%`);

export type CharacteristicKind = "Measured" | "PassFail";
export type CharacteristicInput = { name: string; kind: CharacteristicKind; lowerLimit: number | null; upperLimit: number | null; unit: string | null };
export type InspectionPlan = { itemId: string; itemCode: string; itemName: string; characteristics: CharacteristicInput[] };
export type InspectionStatus = "Open" | "Accepted" | "PartiallyAccepted" | "Rejected" | "Cancelled";
export const LOT_STATUS: Record<InspectionStatus, { label: string; tone: "neutral" | "good" | "warn" | "bad" | "info" }> = {
  Open: { label: "Open", tone: "info" }, Accepted: { label: "Accepted", tone: "good" }, PartiallyAccepted: { label: "Partly accepted", tone: "warn" }, Rejected: { label: "Rejected", tone: "bad" },
  Cancelled: { label: "Cancelled", tone: "neutral" },
};
export type InspectionLot = {
  id: string; number: string | null; branchId: string; origin: "Incoming" | "InProcess" | "Final" | "Other"; goodsReceiptId: string | null; receiptNumber: string | null;
  productionOrderId: string | null; productionOrderNumber: string | null; itemId: string; itemCode: string; itemName: string; quantity: number; sampleSize: number;
  inspectionDate: string; status: InspectionStatus; acceptedQuantity: number; rejectedQuantity: number; decisionNote: string | null; decidedAt: string | null; notes: string | null;
  failed: number; pending: number; nonConformances: { id: string; number: string | null; status: NcrStatus }[];
  warehouseId: string | null; warehouseCode: string | null; automatic: boolean; heldQuantity: number; blockedQuantity: number; releasedFromBlocked: number;
  characteristics: { id: string; lineNo: number; name: string; kind: CharacteristicKind; lowerLimit: number | null; upperLimit: number | null; unit: string | null;
    measuredValue: number | null; passed: boolean | null; result: "Pending" | "Pass" | "Fail"; remarks: string | null }[];
};
export type NcrStatus = "Open" | "Closed" | "Cancelled";
export const NCR_DISPOSITIONS = ["None", "UseAsIs", "Rework", "Scrap", "ReturnToSupplier"] as const;
export const DISPOSITION_LABEL: Record<string, string> = { None: "Not decided", UseAsIs: "Use as is", Rework: "Rework", Scrap: "Scrap", ReturnToSupplier: "Return to supplier" };
export type Ncr = {
  id: string; number: string | null; branchId: string; inspectionLotId: string | null; lotNumber: string | null; itemId: string | null; itemCode: string | null;
  supplierId: string | null; supplierName: string | null; quantity: number | null; reportedDate: string; title: string; description: string | null;
  severity: "Minor" | "Major" | "Critical"; status: NcrStatus; disposition: (typeof NCR_DISPOSITIONS)[number]; rootCause: string | null; closureNote: string | null;
  closedAt: string | null; createdAt: string;
  actions: { id: string; lineNo: number; kind: "Corrective" | "Preventive"; description: string; owner: string | null; dueDate: string | null; status: "Open" | "Done"; outcome: string | null; completedAt: string | null; overdue: boolean }[];
};
export type Gauge = {
  id: string; code: string; name: string; location: string | null; intervalDays: number; lastCalibrated: string | null; nextDue: string | null;
  status: "Active" | "OutOfCalibration" | "Retired"; due: boolean; notes: string | null;
  history: { id: string; calibrationDate: string; passed: boolean; certificateNo: string | null; performedBy: string | null; notes: string | null }[];
};
export type QualitySummary = {
  openLots: number; lotsDecided: number; acceptedQuantity: number; rejectedQuantity: number; acceptancePercent: number | null; openNcrs: number; overdueActions: number; gaugesDue: number;
  suppliers: { supplierId: string; supplierName: string; lots: number; accepted: number; rejected: number; rejectPercent: number | null; ncrs: number }[];
};
export const SEVERITY_TONE = { Minor: "neutral", Major: "warn", Critical: "bad" } as const;

export type Criticality = "Low" | "Medium" | "High";
export type MaintenanceType = "Preventive" | "Breakdown" | "Corrective";
export type MaintenancePriority = "Low" | "Normal" | "High" | "Urgent";
export type MaintenanceStatus = "Open" | "InProgress" | "Completed" | "Cancelled";
export const CRITICALITY_TONE = { Low: "neutral", Medium: "info", High: "warn" } as const;
export const PRIORITY_TONE = { Low: "neutral", Normal: "info", High: "warn", Urgent: "bad" } as const;
export const MWO_STATUS: Record<MaintenanceStatus, { label: string; tone: "neutral" | "good" | "warn" | "bad" | "info" }> = {
  Open: { label: "Open", tone: "info" }, InProgress: { label: "In progress", tone: "warn" }, Completed: { label: "Completed", tone: "good" }, Cancelled: { label: "Cancelled", tone: "neutral" },
};
export type Equipment = {
  id: string; code: string; name: string; branchId: string; workCentreId: string | null; workCentreCode: string | null; fixedAssetId: string | null; location: string | null;
  manufacturer: string | null; model: string | null; serialNo: string | null; installedOn: string | null; criticality: Criticality; isActive: boolean; notes: string | null;
  down: boolean; openWorkOrders: number; plansDue: number;
};
export type MaintenancePlan = {
  id: string; equipmentId: string; equipmentCode: string; name: string; intervalDays: number; tasks: string | null; lastDoneDate: string | null; nextDue: string;
  due: boolean; isActive: boolean; openWorkOrderId: string | null;
};
export type MaintenanceWorkOrder = {
  id: string; number: string | null; branchId: string; equipmentId: string; equipmentCode: string; equipmentName: string; planId: string | null; planName: string | null;
  type: MaintenanceType; priority: MaintenancePriority; description: string; status: MaintenanceStatus; plannedDate: string; breakdownAt: string | null;
  startedAt: string | null; completedAt: string | null; completedDate: string | null; downtimeMinutes: number; labourHours: number; partsCost: number;
  workDone: string | null; assignedTo: string | null; cancelReason: string | null; createdAt: string; overdue: boolean;
  /** Posted spare issues less returns, from stock adjustments linked to this order. */
  sparesCost: number; spareDocuments: number; costJournalId: string | null;
};
export type MaintenanceReport = {
  from: string; to: string; openWorkOrders: number; overdueWorkOrders: number; plansDue: number; preventiveShare: number | null; method: string;
  equipment: { equipmentId: string; code: string; name: string; criticality: Criticality; breakdowns: number; downtimeHours: number; mttrHours: number | null;
    mtbfHours: number | null; preventiveDone: number; preventiveOverdue: number; partsCost: number; labourHours: number }[];
};
