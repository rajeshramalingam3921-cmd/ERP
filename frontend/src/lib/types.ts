export type UserInfo = { id: string; email: string; fullName: string; isSystemAdmin: boolean };
export type Membership = { id: string; code: string; name: string; permissions: string[]; allBranches: boolean };
export type Me = { user: UserInfo; companies: Membership[] };

export type Company = {
  id: string; code: string; name: string; legalName?: string | null; gstin?: string | null; pan?: string | null;
  stateCode?: string | null; address?: string | null; baseCurrency: string; financialYearStartMonth: number;
  requireJournalApproval: boolean; isActive: boolean;
};
export type Branch = { id: string; code: string; name: string; gstin?: string | null; stateCode?: string | null; address?: string | null; isHeadOffice: boolean; isActive: boolean };
export type Department = { id: string; code: string; name: string; isActive: boolean };
export type CostCentre = { id: string; code: string; name: string; isProfitCentre: boolean; isActive: boolean };
export type Period = { id: string; name: string; startDate: string; endDate: string; status: "Open" | "Closed" };
export type FinancialYear = { id: string; code: string; startDate: string; endDate: string; status: "Open" | "Closed"; periods: Period[] };

export const ACCOUNT_TYPES = ["Asset", "Liability", "Equity", "Income", "Expense"] as const;
export type AccountType = (typeof ACCOUNT_TYPES)[number];
export const ACCOUNT_SUBTYPES = ["None", "Cash", "Bank", "Receivable", "Payable", "Inventory", "TaxInput", "TaxOutput", "RetainedEarnings", "OpeningBalance"] as const;
export type Account = {
  id: string; code: string; name: string; type: AccountType; subtype: string; parentId: string | null;
  isGroup: boolean; isSystem: boolean; isActive: boolean; description?: string | null;
};

export type JournalStatus = "Draft" | "PendingApproval" | "Posted" | "Reversed" | "Cancelled";
export type JournalType = "Manual" | "Opening" | "Reversal" | "System";
export type JournalLine = { id: string; lineNo: number; accountId: string; accountCode: string; accountName: string; costCentreId: string | null; debit: number; credit: number; description: string | null };
export type Journal = {
  id: string; number: string | null; branchId: string; branchCode: string; journalDate: string; type: JournalType; status: JournalStatus;
  narration: string; reference: string | null; sourceType: string; sourceId: string | null; totalDebit: number; totalCredit: number;
  reversalOfId: string | null; reversedById: string | null; rejectionReason: string | null;
  createdBy: string | null; createdByName: string | null; createdAt: string; submittedBy: string | null; submittedAt: string | null;
  approvedBy: string | null; approvedByName: string | null; approvedAt: string | null; postedBy: string | null; postedByName: string | null; postedAt: string | null;
  lines: JournalLine[];
};
export type JournalSummary = { id: string; number: string | null; branchId: string; journalDate: string; type: JournalType; status: JournalStatus; narration: string; reference: string | null; totalDebit: number; createdAt: string };
export type Paged<T> = { items: T[]; page: number; pageSize: number; total: number };

export type TrialBalanceRow = { accountId: string; code: string; name: string; type: AccountType; openingDebit: number; openingCredit: number; periodDebit: number; periodCredit: number; closingDebit: number; closingCredit: number };
export type TrialBalance = { from: string; to: string; rows: TrialBalanceRow[]; totalOpeningDebit: number; totalOpeningCredit: number; totalPeriodDebit: number; totalPeriodCredit: number; totalClosingDebit: number; totalClosingCredit: number; isBalanced: boolean };
export type LedgerEntry = { journalId: string; number: string | null; date: string; narration: string; description: string | null; sourceType: string; debit: number; credit: number; balance: number };
export type AccountLedger = { accountId: string; code: string; name: string; type: AccountType; from: string; to: string; openingBalance: number; entries: LedgerEntry[]; totalDebit: number; totalCredit: number; closingBalance: number };
export type StatementLine = { accountId: string; code: string; name: string; groupName: string | null; amount: number };
export type ProfitAndLoss = { from: string; to: string; income: StatementLine[]; expenses: StatementLine[]; totalIncome: number; totalExpenses: number; netProfit: number };
export type BalanceSheet = { asOf: string; assets: StatementLine[]; liabilities: StatementLine[]; equity: StatementLine[]; retainedProfitPriorYears: number; profitCurrentYear: number; totalAssets: number; totalLiabilities: number; totalEquity: number; isBalanced: boolean };
export type Dashboard = {
  from: string; to: string; cashBalance: number; bankBalance: number; receivables: number; payables: number; income: number; expenses: number; netProfit: number;
  pendingApprovals: number; drafts: number; trend: { month: string; income: number; expenses: number }[];
  recent: { id: string; number: string | null; date: string; narration: string; status: JournalStatus; amount: number }[];
  topExpenses: StatementLine[];
};

export type RoleGrantView = { roleId: string; roleName: string; branchId: string | null };
export type CompanyUser = { id: string; email: string; fullName: string; isActive: boolean; lastLoginAt: string | null; roles: RoleGrantView[] };
export type Role = { id: string; name: string; description: string | null; isSystem: boolean; approvalLimit: number | null; permissions: string[] };
export type PermissionInfo = { code: string; description: string };
export type AuditLog = { id: number; timestamp: string; userId: string | null; action: string; entityType: string; entityId: string | null; data: string | null; correlationId: string | null; ipAddress: string | null };
