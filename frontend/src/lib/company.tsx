"use client";
import { createContext, useContext } from "react";
import type { Account, Branch, Company, CostCentre, Membership } from "./types";

export type CompanyCtx = {
  id: string;
  company: Company;
  membership: Membership;
  branches: Branch[];
  accounts: Account[];
  costCentres: CostCentre[];
  has: (permission: string) => boolean;
  base: string;      // API base, /api/v1/companies/{id}
  path: string;      // UI base, /c/{id}
  reloadMasters: () => Promise<void>;
};

export const CompanyContext = createContext<CompanyCtx | null>(null);

export function useCompany() {
  const c = useContext(CompanyContext);
  if (!c) throw new Error("useCompany outside company layout");
  return c;
}
