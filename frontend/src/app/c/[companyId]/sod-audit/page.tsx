"use client";
import Link from "@/components/Link";
import { useMemo, useState } from "react";
import { download, qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { dateTime } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { Alert, Badge, Button, Empty, Field, Loading, PageHeader, Tabs } from "@/components/ui";
import { useT } from "@/lib/i18n";

type Severity = "High" | "Medium";
type SeverityFilter = "All" | Severity;
type TabId = "users" | "roles" | "matrix";

type SodRule = {
  code: string;
  domain: string;
  severity: Severity;
  permissionA: string;
  permissionB: string;
  description: string;
  mitigation: string;
};

type SodRoleConflict = {
  roleId: string;
  roleName: string;
  isSystem: boolean;
  isSystemAdminRole: boolean;
  ruleCode: string;
  domain: string;
  severity: Severity;
  permissionA: string;
  permissionB: string;
  description: string;
  mitigation: string;
};

type SodUserConflict = {
  userId: string;
  fullName: string;
  email: string;
  branchId: string | null;
  branchScope: string;
  holdsAdministratorRole: boolean;
  ruleCode: string;
  domain: string;
  severity: Severity;
  permissionA: string;
  permissionB: string;
  description: string;
  mitigation: string;
  rolesGrantingA: string[];
  rolesGrantingB: string[];
  isCrossRole: boolean;
};

type SodSummary = {
  totalRules: number;
  activeUsers: number;
  usersWithConflicts: number;
  nonAdminUsersWithConflicts: number;
  totalUserConflicts: number;
  highSeverityUserConflicts: number;
  rolesWithConflicts: number;
  nonAdminRolesWithConflicts: number;
  evaluatedAtUtc: string;
};

type SodAuditReport = {
  includeAdministrator: boolean;
  summary: SodSummary;
  rules: SodRule[];
  roleConflicts: SodRoleConflict[];
  userConflicts: SodUserConflict[];
};

const severityTone = (s: Severity): "bad" | "warn" => (s === "High" ? "bad" : "warn");

export default function SodAuditPage() {
  const tl = useT();
  const c = useCompany();
  const [tab, setTab] = useState<TabId>("users");
  const [includeAdministrator, setIncludeAdministrator] = useState(true);
  const [severity, setSeverity] = useState<SeverityFilter>("All");
  const exportAct = useAction();

  const { data, error, loading, reload } = useApi<SodAuditReport>(
    `${c.base}/sod-audit${qs({ includeAdministrator })}`,
  );

  const userConflicts = useMemo(
    () => (data?.userConflicts ?? []).filter((x) => severity === "All" || x.severity === severity),
    [data, severity],
  );

  const roleConflicts = useMemo(
    () => (data?.roleConflicts ?? []).filter((x) => severity === "All" || x.severity === severity),
    [data, severity],
  );

  const rules = useMemo(
    () => (data?.rules ?? []).filter((x) => severity === "All" || x.severity === severity),
    [data, severity],
  );

  const highRuleCount = useMemo(
    () => (data?.rules ?? []).filter((r) => r.severity === "High").length,
    [data],
  );

  const mediumRuleCount = useMemo(
    () => (data?.rules ?? []).filter((r) => r.severity === "Medium").length,
    [data],
  );

  const handleExportCsv = () => {
    void exportAct.run(() =>
      download(`${c.base}/sod-audit${qs({ includeAdministrator, format: "csv" })}`, "sod-audit.csv"),
    );
  };

  return (
    <div className="stack">
      <PageHeader
        title="Segregation of duties (SoD) audit"
        subtitle={
          data
            ? tl("{name} · Branch-scoped conflict matrix across active users and roles · Evaluated {evaluatedAtUtc}", { name: c.company.name, evaluatedAtUtc: dateTime(data.summary.evaluatedAtUtc) })
            : tl("{name} · Branch-scoped conflict matrix across active users and roles.", { name: c.company.name })
        }
        actions={
          <>
            <Button variant="secondary" busy={loading} onClick={() => void reload()}>
              {tl("Refresh")}
            </Button>
            <Button variant="secondary" busy={exportAct.busy} disabled={!data} onClick={handleExportCsv}>
              {tl("Export CSV")}
            </Button>
            <Link className="btn btn-primary" href={`${c.path}/users`}>
              {tl("Manage users & roles")}
            </Link>
          </>
        }
      />

      <Alert>{error ?? exportAct.error}</Alert>

      {loading && !data ? (
        <Loading />
      ) : (
        data && (
          <>
            <div className="grid grid-4">
              <div className="card stat">
                <div className="stat-label">{tl("Non-Admin Users with Conflicts")}</div>
                <div className={`stat-value ${data.summary.nonAdminUsersWithConflicts > 0 ? "neg" : "pos"}`}>
                  {data.summary.nonAdminUsersWithConflicts}
                </div>
                <div className="stat-sub">
                  {tl("{usersWithConflicts} of {activeUsers} active user(s) in total", { usersWithConflicts: data.summary.usersWithConflicts, activeUsers: data.summary.activeUsers })}
                </div>
              </div>

              <div className="card stat">
                <div className="stat-label">{tl("High-Severity Conflicts")}</div>
                <div className={`stat-value ${data.summary.highSeverityUserConflicts > 0 ? "neg" : "pos"}`}>
                  {data.summary.highSeverityUserConflicts}
                </div>
                <div className="stat-sub">
                  {tl("{totalUserConflicts} total user conflict(s)", { totalUserConflicts: data.summary.totalUserConflicts })}
                </div>
              </div>

              <div className="card stat">
                <div className="stat-label">{tl("Conflicting Roles")}</div>
                <div className="stat-value">{data.summary.rolesWithConflicts}</div>
                <div className="stat-sub">
                  {tl("{nonAdminRolesWithConflicts} non-admin role(s)", { nonAdminRolesWithConflicts: data.summary.nonAdminRolesWithConflicts })}
                </div>
              </div>

              <div className="card stat">
                <div className="stat-label">{tl("Active SoD Rules Evaluated")}</div>
                <div className="stat-value">{data.summary.totalRules}</div>
                <div className="stat-sub">
                  {tl("{highRuleCount} High", { highRuleCount })}{" "}· {tl("{mediumRuleCount} Medium", { mediumRuleCount })}
                </div>
              </div>
            </div>

            <div className="filters">
              <Field label="Severity">
                <select value={severity} onChange={(e) => setSeverity(e.target.value as SeverityFilter)}>
                  <option value="All">{tl("All severities")}</option>
                  <option value="High">{tl("High")}</option>
                  <option value="Medium">{tl("Medium")}</option>
                </select>
              </Field>

              <label className="check" style={{ minHeight: 36 }}>
                <input
                  type="checkbox"
                  checked={includeAdministrator}
                  onChange={(e) => setIncludeAdministrator(e.target.checked)}
                />
                <span>{tl("Include Administrator role")}</span>
              </label>
            </div>

            <Tabs
              value={tab}
              onChange={setTab}
              tabs={[
                { id: "users", label: tl("User conflicts ({length})", { length: userConflicts.length }) },
                { id: "roles", label: tl("Role conflicts ({length})", { length: roleConflicts.length }) },
                { id: "matrix", label: tl("SoD rule matrix ({length})", { length: rules.length }) },
              ]}
            />

            {tab === "users" && (
              <div className="card">
                <div className="card-head">
                  <h2>{tl("User-level SoD conflicts")}</h2>
                  <span className="muted small">
                    {tl("Branch-isolated grants do not conflict; All-branches grants intersect every branch.")}
                  </span>
                </div>
                {userConflicts.length === 0 ? (
                  <Empty title="No user conflicts match the current filters.">
                    {!includeAdministrator
                      ? tl("All operational users are free of conflicting permission pairs under the selected severity.")
                      : tl("No active users currently hold conflicting permission pairs.")}
                  </Empty>
                ) : (
                  <div className="table-wrap">
                    <table>
                      <thead>
                        <tr>
                          <th>{tl("User")}</th>
                          <th>{tl("Email")}</th>
                          <th>{tl("Branch scope")}</th>
                          <th>{tl("Rule")}</th>
                          <th>{tl("Conflicting permissions")}</th>
                          <th>{tl("Granted via role(s)")}</th>
                          <th>{tl("Runtime mitigation")}</th>
                        </tr>
                      </thead>
                      <tbody>
                        {userConflicts.map((u, idx) => (
                          <tr key={`${u.userId}-${u.branchId ?? "all"}-${u.ruleCode}-${idx}`}>
                            <td>
                              <strong>{u.fullName}</strong>
                              {u.holdsAdministratorRole && (
                                <>
                                  {" "}
                                  <Badge tone="neutral">{tl("Admin")}</Badge>
                                </>
                              )}
                            </td>
                            <td className="small">{u.email}</td>
                            <td>
                              <Badge tone={u.branchId ? "info" : "neutral"}>{u.branchScope}</Badge>
                            </td>
                            <td>
                              <div className="row gap-sm wrap">
                                <span className="mono">{u.ruleCode}</span>
                                <Badge tone={severityTone(u.severity)}>{u.severity}</Badge>
                              </div>
                              <div className="muted small">{tl(u.domain)}</div>
                            </td>
                            <td>
                              <div className="mono small">
                                {u.permissionA} + {u.permissionB}
                              </div>
                              <div className="muted small">{tl(u.description)}</div>
                            </td>
                            <td>
                              {u.isCrossRole ? (
                                <>
                                  <Badge tone="warn">{tl("Cross-role")}</Badge>
                                  <div className="small">
                                    {u.rolesGrantingA.join(", ")} + {u.rolesGrantingB.join(", ")}
                                  </div>
                                </>
                              ) : (
                                <>
                                  <div className="small">
                                    {Array.from(new Set([...u.rolesGrantingA, ...u.rolesGrantingB])).join(", ")}
                                  </div>
                                  <div className="muted small">{tl("Single role")}</div>
                                </>
                              )}
                            </td>
                            <td className="small muted">{tl(u.mitigation)}</td>
                          </tr>
                        ))}
                      </tbody>
                    </table>
                  </div>
                )}
              </div>
            )}

            {tab === "roles" && (
              <div className="card">
                <div className="card-head">
                  <h2>{tl("Role-level SoD conflicts")}</h2>
                  <span className="muted small">
                    {tl("Roles whose permission set combines both sides of an SoD rule.")}
                  </span>
                </div>
                {roleConflicts.length === 0 ? (
                  <Empty title="No role conflicts match the current filters." />
                ) : (
                  <div className="table-wrap">
                    <table>
                      <thead>
                        <tr>
                          <th>{tl("Role")}</th>
                          <th>{tl("Type")}</th>
                          <th>{tl("Rule")}</th>
                          <th>{tl("Conflicting permissions")}</th>
                          <th>{tl("Mitigation")}</th>
                        </tr>
                      </thead>
                      <tbody>
                        {roleConflicts.map((r) => (
                          <tr key={`${r.roleId}-${r.ruleCode}`}>
                            <td>
                              <strong>{r.roleName}</strong>
                            </td>
                            <td>
                              {r.isSystem ? (
                                <Badge tone="neutral">{tl("System")}</Badge>
                              ) : (
                                <Badge tone="info">{tl("Custom")}</Badge>
                              )}
                            </td>
                            <td>
                              <div className="row gap-sm wrap">
                                <span className="mono">{r.ruleCode}</span>
                                <Badge tone={severityTone(r.severity)}>{r.severity}</Badge>
                              </div>
                              <div className="muted small">{tl(r.domain)}</div>
                            </td>
                            <td>
                              <div className="mono small">
                                {r.permissionA} + {r.permissionB}
                              </div>
                              <div className="muted small">{tl(r.description)}</div>
                            </td>
                            <td className="small muted">{tl(r.mitigation)}</td>
                          </tr>
                        ))}
                      </tbody>
                    </table>
                  </div>
                )}
              </div>
            )}

            {tab === "matrix" && (
              <div className="card">
                <div className="card-head">
                  <h2>{tl("SoD rule matrix")}</h2>
                  <span className="muted small">
                    {tl("Authoritative toxic permission pairs enforced across Vornlo ERP.")}
                  </span>
                </div>
                {rules.length === 0 ? (
                  <Empty title="No rules match the selected severity." />
                ) : (
                  <div className="table-wrap">
                    <table>
                      <thead>
                        <tr>
                          <th>{tl("Code")}</th>
                          <th>{tl("Domain")}</th>
                          <th>{tl("Severity")}</th>
                          <th>{tl("Permission A")}</th>
                          <th>{tl("Permission B")}</th>
                          <th>{tl("Risk description")}</th>
                          <th>{tl("Runtime control / mitigation")}</th>
                        </tr>
                      </thead>
                      <tbody>
                        {rules.map((r) => (
                          <tr key={r.code}>
                            <td className="mono">
                              <strong>{r.code}</strong>
                            </td>
                            <td>{tl(r.domain)}</td>
                            <td>
                              <Badge tone={severityTone(r.severity)}>{r.severity}</Badge>
                            </td>
                            <td className="mono small">{r.permissionA}</td>
                            <td className="mono small">{r.permissionB}</td>
                            <td>{tl(r.description)}</td>
                            <td className="small muted">{tl(r.mitigation)}</td>
                          </tr>
                        ))}
                      </tbody>
                    </table>
                  </div>
                )}
              </div>
            )}
          </>
        )
      )}
    </div>
  );
}
