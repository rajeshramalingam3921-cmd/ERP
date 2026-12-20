// Read-only registers: customer returns (5.8), maintenance spare parts (9.6) and work-order history (9.9).
export type SalesReturnRow = {
  noteId: string; noteNumber: string | null; noteDate: string; status: string; customerId: string; customerCode: string; customerName: string;
  invoiceId: string; invoiceNumber: string | null; itemId: string | null; itemCode: string | null; description: string; quantity: number;
  taxableAmount: number; taxAmount: number; totalAmount: number; reason: string | null; warehouseCode: string | null; stockReturned: boolean;
};
export type RegisterGroup = { id: string; code: string; name: string; notes: number; quantity: number; taxableAmount: number };
export type SalesReturnRegister = {
  from: string; to: string; summary: { notes: number; posted: number; pending: number; taxableAmount: number; totalAmount: number };
  rows: SalesReturnRow[]; byItem: RegisterGroup[]; byCustomer: RegisterGroup[]; truncated: boolean;
};
export type SparePartRow = {
  itemId: string; itemCode: string; itemName: string; issuedQuantity: number; issuedValue: number; workOrders: number; equipment: string[];
  lastIssued: string | null; reservedOpen: number; onHand: number | null; reorderLevel: number; belowReorder: boolean;
};
export type SparePartRegister = { from: string; to: string; issuedValue: number; items: SparePartRow[]; stockShown: boolean };
export type WorkOrderHistoryRow = {
  id: string; number: string | null; equipmentId: string; equipmentCode: string; equipmentName: string; type: "Preventive" | "Breakdown" | "Corrective";
  description: string; completedDate: string | null; downtimeHours: number; labourHours: number; partsCost: number; sparesCost: number; totalCost: number; assignedTo: string | null;
};
export type MaintenanceMonth = { month: string; breakdowns: number; preventive: number; corrective: number; downtimeHours: number; labourHours: number; cost: number };
export type WorkOrderHistory = {
  from: string; to: string; completed: number; downtimeHours: number; labourHours: number; cost: number; months: MaintenanceMonth[]; rows: WorkOrderHistoryRow[]; truncated: boolean;
};
