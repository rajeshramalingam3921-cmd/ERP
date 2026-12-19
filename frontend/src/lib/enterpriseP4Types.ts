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
