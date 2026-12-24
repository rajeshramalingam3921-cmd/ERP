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

/** First day of the month of an ISO date or a yyyy-mm value. */
export const monthStart = (s: string) => `${s.slice(0, 7)}-01`;

// ---- provisions, full-and-final settlements, payroll distribution (Phase 9)
export type ProvisionKind = "Gratuity" | "LeaveEncashment";
export const PROVISION_KIND_LABEL: Record<ProvisionKind, string> = { Gratuity: "Gratuity", LeaveEncashment: "Leave encashment" };
export type CandidateStage = "Applied" | "Screening" | "Interview" | "Offer" | "Hired" | "Rejected" | "Withdrawn";
/** "Applied" alone would be translated as an applied amendment or an allocated receipt. */
export const CANDIDATE_STAGE_LABEL: Record<CandidateStage, string> = {
  Applied: "Application received", Screening: "Screening", Interview: "Interview", Offer: "Offer", Hired: "Hired", Rejected: "Rejected", Withdrawn: "Withdrawn",
};
export type ServiceYearsBasis = "Exact" | "Completed" | "RoundUpFromMonths";
export const YEARS_BASIS_LABEL: Record<ServiceYearsBasis, string> = {
  Exact: "Exact (years and months as a fraction)", Completed: "Completed years only", RoundUpFromMonths: "Completed years, rounded up from N months",
};
export type ProvisionRule = {
  id: string; kind: ProvisionKind; isActive: boolean; daysPerYear: number; divisor: number; eligibilityYears: number; provideBeforeEligibility: boolean;
  yearsBasis: ServiceYearsBasis; roundUpMonths: number; maxAmount: number | null; leaveTypeId: string | null; maxDays: number | null;
  expenseAccountId: string; provisionAccountId: string; componentIds: string[]; notes: string | null; summary: string; reviewNotice: string;
};
export type ProvisionLine = {
  employeeId: string; employeeCode: string; employeeName: string; branchId: string; wage: number; serviceYears: number; days: number; eligible: boolean;
  required: number; previous: number; change: number; basis: string | null;
};
export type ProvisionReport = { kind: ProvisionKind; asOf: string; ruleSummary: string; lines: ProvisionLine[]; required: number; previous: number; change: number; reviewNotice: string };
export type ProvisionRunStatus = "Draft" | "Posted" | "Reversed";
export type ProvisionRunListItem = { id: string; kind: ProvisionKind; asOf: string; status: ProvisionRunStatus; employees: number; required: number; change: number; createdAt: string };
export type ProvisionRun = {
  id: string; kind: ProvisionKind; asOf: string; status: ProvisionRunStatus; ruleSummary: string; required: number; previous: number; change: number;
  journalIds: string[]; createdBy: string | null; createdAt: string; postedBy: string | null; postedAt: string | null; reverseReason: string | null;
  lines: ProvisionLine[]; reviewNotice: string;
};

export type SettlementStatus = "Draft" | "PendingApproval" | "Approved" | "Paid" | "Cancelled";
export type SettlementLineKind = "Earning" | "Deduction" | "EmployerContribution" | "LeaveEncashment" | "Gratuity" | "AdvanceRecovery" | "OtherEarning" | "OtherDeduction";
export const SETTLEMENT_KIND_LABEL: Record<SettlementLineKind, string> = {
  Earning: "Salary", Deduction: "Deduction", EmployerContribution: "Employer contribution", LeaveEncashment: "Leave encashment", Gratuity: "Gratuity",
  AdvanceRecovery: "Advance recovery", OtherEarning: "Other earning", OtherDeduction: "Other deduction",
};
export const isSettlementDeduction = (k: SettlementLineKind) => k === "Deduction" || k === "OtherDeduction" || k === "AdvanceRecovery";
export type SettlementLine = {
  lineNo: number; kind: SettlementLineKind; description: string; amount: number; accountId: string; provisionAccountId: string | null; provisionUsed: number; basis: string | null;
};
export type Settlement = {
  id: string; employeeId: string; employeeCode: string; employeeName: string; branchId: string; branchName: string; dateOfJoining: string; exitDate: string;
  exitReason: string | null; settlementDate: string; salaryDays: number; serviceYears: number; leaveDays: number; gratuityOverride: number | null;
  leaveEncashmentOverride: number | null; overrideNote: string | null; lines: SettlementLine[]; totalEarnings: number; totalDeductions: number; net: number;
  status: SettlementStatus; notes: string | null; createdBy: string | null; createdAt: string; submittedBy: string | null; submittedAt: string | null;
  approvedBy: string | null; approvedAt: string | null; rejectionReason: string | null; journalId: string | null; paymentDate: string | null;
  paidFromAccountId: string | null; paymentReference: string | null; paymentJournalId: string | null; cancelReason: string | null; reviewNotice: string;
};
export type SettlementListItem = { id: string; employeeId: string; employeeCode: string; employeeName: string; exitDate: string; settlementDate: string; net: number; status: SettlementStatus; createdAt: string };
export type SettlementSuggestion = {
  employeeId: string; exitDate: string; employedDaysInExitMonth: number; payrollCoversExitMonth: boolean; suggestedSalaryDays: number;
  hasGratuityRule: boolean; hasLeaveRule: boolean; note: string;
};

export type BankTransfer = {
  runId: string; month: string; unpaidOnly: boolean; total: number; notice: string;
  rows: { employeeId: string; employeeCode: string; employeeName: string; bankName: string | null; accountNumber: string; ifsc: string; amount: number; reference: string; paymentRecorded: boolean }[];
  missing: { employeeId: string; employeeCode: string; employeeName: string; amount: number; reason: string }[];
};
export type PayslipEmailState = "NotQueued" | "NoAddress" | "Queued" | "Sent" | "Failed";
export const EMAIL_STATE_LABEL: Record<PayslipEmailState, string> = { NotQueued: "Not queued", NoAddress: "No e-mail address", Queued: "Queued", Sent: "Sent", Failed: "Failed" };
export type PayslipEmailStatus = {
  runId: string; runStatus: PayrollRunStatus; channelConfigured: boolean; channelName: string; notQueued: number; noAddress: number; queued: number; sent: number; failed: number;
  rows: { employeeId: string; employeeCode: string; employeeName: string; state: PayslipEmailState; address: string | null; queuedAt: string | null; sentAt: string | null; attempts: number; lastError: string | null }[];
};

export type StatutoryReturnSettings = {
  epfWageComponentIds: string[]; epfEmployeeComponentId: string | null; epsComponentId: string | null; epfEmployerComponentId: string | null;
  pensionWageCeiling: number | null; esiWageComponentIds: string[]; esiEmployeeComponentId: string | null; esiEmployerComponentId: string | null;
  pfConfigured: boolean; esiConfigured: boolean;
};
export type ReturnException = { employeeCode: string; employeeName: string; code: string; message: string };
export type EcrRow = {
  employeeId: string; employeeCode: string; uan: string; name: string; grossWages: number; epfWages: number; epsWages: number; edliWages: number;
  epfContribution: number; epsContribution: number; epfEpsDifference: number; ncpDays: number; refundOfAdvances: number;
};
export type EcrReturn = { month: string; rows: EcrRow[]; exceptions: ReturnException[]; totalEpfWages: number; totalEpfContribution: number;
  totalEpsContribution: number; totalEpfEpsDifference: number; fileName: string };
export type EsiRow = { employeeId: string; employeeCode: string; ipNumber: string; name: string; days: number; wages: number; reasonCode: string | null;
  lastWorkingDay: string | null; employeeContribution: number; employerContribution: number };
export type EsiReturn = { month: string; rows: EsiRow[]; exceptions: ReturnException[]; totalWages: number; totalEmployeeContribution: number;
  totalEmployerContribution: number; fileName: string };
