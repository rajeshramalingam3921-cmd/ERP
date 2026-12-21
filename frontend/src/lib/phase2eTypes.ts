// Service entry sheets (3.8), operation clocks (7.3) and KPI dashboards (1.12).
import type { Kpi, OverviewPeriod } from "@/lib/overviewTypes";

export type ServiceEntryStatus = "Draft" | "Submitted" | "Approved" | "Cancelled";
export type ServiceEntryLine = { id: string; lineNo: number; purchaseOrderLineId: string; description: string; uom: string; quantity: number; rate: number; amount: number; remarks: string | null };
export type ServiceEntry = {
  id: string; number: string | null; branchId: string; purchaseOrderId: string; purchaseOrderNumber: string | null; supplierId: string; supplierName: string;
  entryDate: string; periodFrom: string; periodTo: string; workDone: string; supplierReference: string | null; status: ServiceEntryStatus; totalAmount: number;
  createdBy: string | null; createdByName: string | null; submittedAt: string | null; approvedByName: string | null; approvedAt: string | null; rejectionReason: string | null;
  cancelReason: string | null; goodsReceiptId: string | null; goodsReceiptNumber: string | null; createdAt: string; lines: ServiceEntryLine[];
};
export type ServiceOrderLine = { id: string; lineNo: number; description: string; uom: string; rate: number; ordered: number; received: number; pending: number; open: number };
export type ServiceOrder = { id: string; number: string | null; supplierId: string; supplierName: string; orderDate: string; lines: ServiceOrderLine[] };

export type ClockActivity = "Setup" | "Run" | "Downtime";
export type ClockStatus = "Running" | "Stopped" | "Cancelled";
export type DowntimeReason = "Breakdown" | "Changeover" | "MaterialShortage" | "QualityIssue" | "NoOperator" | "PlannedMaintenance" | "PowerFailure" | "Other";
export const DOWNTIME_REASONS: DowntimeReason[] = ["Breakdown", "Changeover", "MaterialShortage", "QualityIssue", "NoOperator", "PlannedMaintenance", "PowerFailure", "Other"];
export type Clock = {
  id: string; productionOrderId: string; orderNumber: string | null; itemCode: string; routingOperationId: string | null; operationSequence: number | null;
  operationDescription: string | null; workCentreId: string; workCentreCode: string; activity: ClockActivity; downtimeReason: DowntimeReason | null;
  operator: string | null; startedAt: string; stoppedAt: string | null; stoppedByName: string | null; status: ClockStatus; minutes: number | null;
  confirmationId: string | null; cancelReason: string | null; startedByName: string | null;
};
export type ClockBoard = { serverNow: string; clocks: Clock[] };
export type ClockChoices = {
  orders: { id: string; number: string | null; itemCode: string; plannedQuantity: number; completedQuantity: number;
    operations: { id: string; sequence: number; description: string; workCentreId: string; workCentreCode: string }[] }[];
  workCentres: { id: string; code: string; name: string }[];
};

export type KpiTile = { key: string; source: string; sourceLabel: string; kpi: Kpi };
export type KpiCatalogueEntry = { key: string; source: string; sourceLabel: string; label: string; unit: Kpi["unit"] };
export type KpiBoard = { period: OverviewPeriod; tiles: KpiTile[]; isDefault: boolean };
