// Types for the HR, payroll and fixed-asset APIs (Phase 6). Amounts are decimal numbers from the server; never computed in floating point here.

export type Designation = { id: string; code: string; name: string; isActive: boolean };
export type EmploymentType = "Permanent" | "Probation" | "Contract" | "Intern" | "Consultant";
export const EMPLOYMENT_TYPES: EmploymentType[] = ["Permanent", "Probation", "Contract", "Intern", "Consultant"];
export type ExitReason = "Resignation" | "Termination" | "Retirement" | "ContractEnd" | "Death" | "Other";
export const EXIT_REASONS: ExitReason[] = ["Resignation", "Termination", "Retirement", "ContractEnd", "Death", "Other"];
export type Gender = "Female" | "Male" | "Other" | "Undisclosed";

export type EmployeePersonal = {
  dateOfBirth: string | null; gender: Gender | null; personalEmail: string | null; personalPhone: string | null; address: string | null;
  emergencyContact: string | null; pan: string | null; uan: string | null; esiNumber: string | null; bankName: string | null;
  bankAccountNumber: string | null; bankIfsc: string | null;
};
export type Employee = {
  id: string; branchId: string; code: string; name: string; departmentId: string | null; departmentName: string | null; designationId: string | null;
  designationName: string | null; managerId: string | null; managerName: string | null; employmentType: EmploymentType; dateOfJoining: string;
  confirmationDate: string | null; workEmail: string | null; workPhone: string | null; status: "Active" | "Exited"; exitDate: string | null;
  exitReason: ExitReason | null; createdAt: string; personal: EmployeePersonal | null;
};
export type EmploymentEvent = { id: string; type: string; effectiveDate: string; details: string; notes: string | null; by: string | null; at: string };

export type LeaveType = { id: string; code: string; name: string; isPaid: boolean; allowHalfDay: boolean; countNonWorkingDays: boolean; allowNegativeBalance: boolean; isActive: boolean };
export type LeaveBalance = { leaveTypeId: string; code: string; name: string; credited: number; taken: number; balance: number; pending: number; available: number };
export type LeaveApplication = {
  id: string; employeeId: string; employeeCode: string; employeeName: string; leaveTypeId: string; leaveTypeCode: string; isPaid: boolean;
  fromDate: string; toDate: string; halfDayStart: boolean; halfDayEnd: boolean; days: number; reason: string | null;
  status: "Pending" | "Approved" | "Rejected" | "Cancelled"; createdBy: string | null; createdAt: string; decidedBy: string | null; decidedAt: string | null; decisionNote: string | null;
};
export type Holiday = { id: string; branchId: string | null; branchName: string | null; date: string; name: string };
export type HrSettings = { weeklyOffDays: string[]; unmarkedAttendance: "Present" | "Absent" };
export type AttendanceSummaryRow = {
  employeeId: string; code: string; name: string; branchId: string; employedDays: number; workingDays: number; nonWorkingDays: number; presentDays: number;
  paidLeaveDays: number; unpaidLeaveDays: number; absentDays: number; unmarkedDays: number; lopDays: number; payableDays: number;
};
export type AttendanceMonth = { month: string; isLocked: boolean; lockedBy: string | null; lockedAt: string | null; unmarkedAttendance: string; rows: AttendanceSummaryRow[] };
export type AttendanceStatus = "Present" | "Absent" | "HalfDay" | "OnDuty";
export type AttendanceSheet = {
  month: string; isLocked: boolean; weeklyOffDays: string[];
  employees: {
    employeeId: string; code: string; name: string; branchId: string; employedFrom: string; employedTo: string; nonWorkingDates: string[];
    marks: { date: string; status: AttendanceStatus; notes: string | null }[];
    leave: { date: string; fraction: number; leaveTypeCode: string; isPaid: boolean; leaveApplicationId: string }[];
  }[];
};

export type PayComponentKind = "Earning" | "Deduction" | "EmployerContribution";
export type PayCalculation = "Fixed" | "PercentOfBase" | "Slab";
export type PayRate = { effectiveFrom: string; rate: number; baseCeiling: number | null; maxAmount: number | null; eligibleGrossLimit: number | null };
export type PaySlab = { effectiveFrom: string; stateCode: string | null; minGross: number; maxGross: number | null; amount: number };
export type PayComponent = {
  id: string; code: string; name: string; kind: PayComponentKind; calculation: PayCalculation; prorate: boolean; roundToRupee: boolean;
  expenseAccountId: string | null; payableAccountId: string | null; displayOrder: number; isActive: boolean; baseComponentIds: string[];
  rates: PayRate[]; slabs: PaySlab[];
};
export type SalaryRevision = {
  id: string; effectiveFrom: string; notes: string | null; createdBy: string | null; createdAt: string;
  lines: { componentId: string; code: string; name: string; kind: PayComponentKind; calculation: PayCalculation; amount: number | null }[];
};
export type PayLine = { componentId: string; code: string; name: string; kind: PayComponentKind; calculation: PayCalculation; fullAmount: number; amount: number; basis: string | null };
export type SalaryPreview = {
  employeeId: string; month: string; revisionFrom: string; daysInMonth: number; payableDays: number; lines: PayLine[]; fullGross: number; gross: number;
  deductions: number; net: number; employerContributions: number; costToCompany: number;
};

export type PayrollSettings = { salaryPayableAccountId: string | null; employeeAdvanceAccountId: string | null };
export type Advance = {
  id: string; employeeId: string; employeeCode: string; employeeName: string; advanceDate: string; amount: number; paidFromAccountId: string;
  monthlyRecovery: number; recoverFrom: string; status: "Pending" | "Approved" | "Rejected" | "Cancelled"; recovered: number; outstanding: number;
  journalId: string | null; notes: string | null; decisionNote: string | null; createdBy: string | null; createdAt: string;
};
export type Reimbursement = {
  id: string; employeeId: string; employeeCode: string; employeeName: string; claimDate: string; description: string; amount: number;
  expenseAccountId: string; status: "Pending" | "Approved" | "Rejected"; payrollRunId: string | null; decisionNote: string | null; createdBy: string | null; createdAt: string;
};
export type PayrollRunStatus = "Draft" | "PendingApproval" | "Approved" | "Cancelled";
export type PayrollRunListItem = { id: string; month: string; status: PayrollRunStatus; employees: number; gross: number; net: number; createdAt: string };
export type PayslipSummary = {
  id: string; employeeId: string; employeeCode: string; employeeName: string; branchId: string; payableDays: number; lopDays: number; gross: number;
  deductions: number; advanceRecovery: number; reimbursements: number; net: number; employerContributions: number; paid: boolean;
};
export type SalaryPayment = {
  id: string; paymentDate: string; paidFromAccountId: string; amount: number; employees: number; reference: string | null; status: "Posted" | "Cancelled";
  journalIds: string[]; cancelReason: string | null; createdAt: string;
};
export type PayrollRun = {
  id: string; month: string; status: PayrollRunStatus; gross: number; deductions: number; advanceRecovery: number; reimbursements: number; net: number;
  employerContributions: number; paid: number; journalIds: string[]; createdBy: string | null; createdAt: string; submittedBy: string | null;
  submittedAt: string | null; approvedBy: string | null; approvedAt: string | null; rejectionReason: string | null; cancelReason: string | null;
  payslips: PayslipSummary[]; componentTotals: { kind: string; code: string; name: string; amount: number }[];
  skipped: { employeeId: string; code: string; name: string; reason: string }[]; payments: SalaryPayment[];
};
export type Payslip = {
  id: string; payrollRunId: string; month: string; runStatus: PayrollRunStatus; employeeId: string; employeeCode: string; employeeName: string;
  designation: string | null; department: string | null; branchName: string; dateOfJoining: string; pan: string | null; uan: string | null; bankAccount: string | null;
  daysInMonth: number; payableDays: number; lopDays: number; lines: { kind: string; code: string; name: string; fullAmount: number; amount: number; basis: string | null }[];
  gross: number; deductions: number; advanceRecovery: number; reimbursements: number; net: number; employerContributions: number; salaryPaymentId: string | null; paidOn: string | null;
};
export type EmployeePayslipItem = { id: string; payrollRunId: string; month: string; payableDays: number; gross: number; deductions: number; net: number; paid: boolean };

// ---- fixed assets
export type DepreciationMethod = "StraightLine" | "WrittenDownValue";
export const METHOD_LABEL: Record<DepreciationMethod, string> = { StraightLine: "Straight line", WrittenDownValue: "Written-down value" };
export type AssetCategory = {
  id: string; code: string; name: string; assetAccountId: string; accumulatedDepreciationAccountId: string; depreciationExpenseAccountId: string;
  disposalGainAccountId: string; disposalLossAccountId: string; defaultMethod: DepreciationMethod; defaultUsefulLifeMonths: number | null;
  defaultWdvRate: number | null; defaultResidualPercent: number; taxHalfRateDaysThreshold: number | null; taxOpeningWdv: number;
  taxOpeningYearStart: string | null; taxRates: { effectiveFrom: string; rate: number }[]; isActive: boolean;
};
export type AssetStatus = "Draft" | "Capitalised" | "Disposed";
export type FixedAsset = {
  id: string; branchId: string; branchName: string; categoryId: string; categoryCode: string; code: string; name: string; description: string | null;
  serialNumber: string | null; location: string | null; custodianId: string | null; custodianName: string | null; supplierId: string | null;
  acquisitionDate: string | null; capitalisationDate: string | null; cost: number; accumulatedDepreciation: number; netBookValue: number;
  residualValue: number; method: DepreciationMethod; usefulLifeMonths: number | null; wdvRate: number | null; depreciatedTo: string | null;
  monthsDepreciated: number; status: AssetStatus; disposalDate: string | null; pendingTransactionId: string | null; createdAt: string;
};
export type AssetTxType = "Capitalisation" | "Transfer" | "Impairment" | "Disposal" | "Revision";
export type AssetTransaction = {
  id: string; assetId: string; assetCode: string; assetName: string; type: AssetTxType; status: "Pending" | "Posted" | "Rejected" | "Cancelled";
  date: string; amount: number; creditAccountId: string | null; proceedsAccountId: string | null; expenseAccountId: string | null; clearingAccountId: string | null;
  partyType: string | null; partyId: string | null; openingAccumulated: number; openingDepreciatedTo: string | null; toBranchId: string | null;
  toLocation: string | null; toCustodianId: string | null; clearCustodian: boolean; method: DepreciationMethod | null; usefulLifeMonths: number | null;
  wdvRate: number | null; residualValue: number | null; notes: string | null; depreciationCharged: number; gainLoss: number; journalIds: string[];
  decisionNote: string | null; createdBy: string | null; createdAt: string; decidedBy: string | null; decidedAt: string | null;
};
export type AssetBookEntry = { date: string; kind: string; costChange: number; depreciationChange: number; impairmentChange: number; sourceType: string; sourceId: string };
export type ScheduleMonth = { month: string; openingNbv: number; amount: number; closingNbv: number };
export type DepreciationRunListItem = { id: string; month: string; status: "Draft" | "Posted" | "Reversed"; total: number; assets: number; createdAt: string };
export type DepreciationRun = {
  id: string; month: string; status: "Draft" | "Posted" | "Reversed"; total: number; journalIds: string[]; createdBy: string | null; createdAt: string;
  postedBy: string | null; postedAt: string | null; reversalReason: string | null;
  lines: { assetId: string; assetCode: string; assetName: string; branchId: string; fromMonth: string; months: number; openingNbv: number; amount: number }[];
};
export type AssetRegister = {
  asOf: string; cost: number; accumulatedDepreciation: number; impairment: number; netBookValue: number;
  rows: { assetId: string; code: string; name: string; categoryCode: string; branchId: string; location: string | null; custodianName: string | null;
    capitalisationDate: string | null; cost: number; accumulatedDepreciation: number; impairment: number; netBookValue: number; status: string }[];
};
export type MovementRow = {
  assetId: string; code: string; name: string; categoryCode: string; openingCost: number; openingAccumulated: number; additions: number; broughtIn: number;
  depreciation: number; impairment: number; disposalCost: number; disposalAccumulated: number; closingCost: number; closingAccumulated: number;
  openingNbv: number; closingNbv: number;
};
export type AssetMovement = { from: string; to: string; rows: MovementRow[]; totals: MovementRow };
export type TaxDepreciation = {
  yearStart: string; yearEnd: string; depreciation: number;
  rows: { categoryId: string; code: string; name: string; rate: number | null; opening: number; additions: number; additionsHalfRate: number; deletions: number;
    base: number; depreciation: number; closing: number; note: string | null }[];
};

export const monthLabel = (iso: string) => new Date(`${iso.slice(0, 7)}-01T00:00:00`).toLocaleDateString("en-IN", { month: "long", year: "numeric" });
/** First day of the month of an ISO date or a yyyy-mm value. */
export const monthStart = (s: string) => `${s.slice(0, 7)}-01`;
