"use client";
import Link from "@/components/Link";
import { useMemo, useState } from "react";
import { download, qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { dateTime } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { Alert, Badge, Button, Empty, Field, Loading, PageHeader, Tabs } from "@/components/ui";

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
            ? `${c.company.name} · Branch-scoped conflict matrix across active users and roles · Evaluated ${dateTime(data.summary.evaluatedAtUtc)}`
            : `${c.company.name} · Branch-scoped conflict matrix across active users and roles.`
        }
        actions={
          <>
            <Button variant="secondary" busy={loading} onClick={() => void reload()}>
              Refresh
            </Button>
            <Button variant="secondary" busy={exportAct.busy} disabled={!data} onClick={handleExportCsv}>
              Export CSV
            </Button>
            <Link className="btn btn-primary" href={`${c.path}/users`}>
              Manage users &amp; roles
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
                <div className="stat-label">Non-Admin Users with Conflicts</div>
                <div className={`stat-value ${data.summary.nonAdminUsersWithConflicts > 0 ? "neg" : "pos"}`}>
                  {data.summary.nonAdminUsersWithConflicts}
                </div>
                <div className="stat-sub">
                  {data.summary.usersWithConflicts} total of {data.summary.activeUsers} active user(s)
                </div>
              </div>

              <div className="card stat">
                <div className="stat-label">High-Severity Conflicts</div>
                <div className={`stat-value ${data.summary.highSeverityUserConflicts > 0 ? "neg" : "pos"}`}>
                  {data.summary.highSeverityUserConflicts}
                </div>
                <div className="stat-sub">
                  {data.summary.totalUserConflicts} total user conflict(s)
                </div>
              </div>

              <div className="card stat">
                <div className="stat-label">Conflicting Roles</div>
                <div className="stat-value">{data.summary.rolesWithConflicts}</div>
                <div className="stat-sub">
                  {data.summary.nonAdminRolesWithConflicts} non-admin role(s)
                </div>
              </div>

              <div className="card stat">
                <div className="stat-label">Active SoD Rules Evaluated</div>
                <div className="stat-value">{data.summary.totalRules}</div>
                <div className="stat-sub">
                  {highRuleCount} High · {mediumRuleCount} Medium
                </div>
              </div>
            </div>

            <div className="filters">
              <Field label="Severity">
                <select value={severity} onChange={(e) => setSeverity(e.target.value as SeverityFilter)}>
                  <option value="All">All severities</option>
                  <option value="High">High</option>
                  <option value="Medium">Medium</option>
                </select>
              </Field>

              <label className="check" style={{ minHeight: 36 }}>
                <input
                  type="checkbox"
                  checked={includeAdministrator}
                  onChange={(e) => setIncludeAdministrator(e.target.checked)}
                />
                <span>Include Administrator role</span>
              </label>
            </div>

            <Tabs
              value={tab}
              onChange={setTab}
              tabs={[
                { id: "users", label: `User conflicts (${userConflicts.length})` },
                { id: "roles", label: `Role conflicts (${roleConflicts.length})` },
                { id: "matrix", label: `SoD rule matrix (${rules.length})` },
              ]}
            />

            {tab === "users" && (
              <div className="card">
                <div className="card-head">
                  <h2>User-level SoD conflicts</h2>
                  <span className="muted small">
                    Branch-isolated grants do not conflict; All-branches grants intersect every branch.
                  </span>
                </div>
                {userConflicts.length === 0 ? (
                  <Empty title="No user conflicts match the current filters.">
                    {!includeAdministrator
                      ? "All operational users are free of conflicting permission pairs under the selected severity."
                      : "No active users currently hold conflicting permission pairs."}
                  </Empty>
                ) : (
                  <div className="table-wrap">
                    <table>
                      <thead>
                        <tr>
                          <th>User</th>
                          <th>Email</th>
                          <th>Branch scope</th>
                          <th>Rule</th>
                          <th>Conflicting permissions</th>
                          <th>Granted via role(s)</th>
                          <th>Runtime mitigation</th>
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
                                  <Badge tone="neutral">Admin</Badge>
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
                              <div className="muted small">{u.domain}</div>
                            </td>
                            <td>
                              <div className="mono small">
                                {u.permissionA} + {u.permissionB}
                              </div>
                              <div className="muted small">{u.description}</div>
                            </td>
                            <td>
                              {u.isCrossRole ? (
                                <>
                                  <Badge tone="warn">Cross-role</Badge>
                                  <div className="small">
                                    {u.rolesGrantingA.join(", ")} + {u.rolesGrantingB.join(", ")}
                                  </div>
                                </>
                              ) : (
                                <>
                                  <div className="small">
                                    {Array.from(new Set([...u.rolesGrantingA, ...u.rolesGrantingB])).join(", ")}
                                  </div>
                                  <div className="muted small">Single role</div>
                                </>
                              )}
                            </td>
                            <td className="small muted">{u.mitigation}</td>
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
                  <h2>Role-level SoD conflicts</h2>
                  <span className="muted small">
                    Roles whose permission set combines both sides of an SoD rule.
                  </span>
                </div>
                {roleConflicts.length === 0 ? (
                  <Empty title="No role conflicts match the current filters." />
                ) : (
                  <div className="table-wrap">
                    <table>
                      <thead>
                        <tr>
                          <th>Role</th>
                          <th>Type</th>
                          <th>Rule</th>
                          <th>Conflicting permissions</th>
                          <th>Mitigation</th>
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
                                <Badge tone="neutral">System</Badge>
                              ) : (
                                <Badge tone="info">Custom</Badge>
                              )}
                            </td>
                            <td>
                              <div className="row gap-sm wrap">
                                <span className="mono">{r.ruleCode}</span>
                                <Badge tone={severityTone(r.severity)}>{r.severity}</Badge>
                              </div>
                              <div className="muted small">{r.domain}</div>
                            </td>
                            <td>
                              <div className="mono small">
                                {r.permissionA} + {r.permissionB}
                              </div>
                              <div className="muted small">{r.description}</div>
                            </td>
                            <td className="small muted">{r.mitigation}</td>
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
                  <h2>SoD rule matrix</h2>
                  <span className="muted small">
                    Authoritative toxic permission pairs enforced across Vornlo ERP.
                  </span>
                </div>
                {rules.length === 0 ? (
                  <Empty title="No rules match the selected severity." />
                ) : (
                  <div className="table-wrap">
                    <table>
                      <thead>
                        <tr>
                          <th>Code</th>
                          <th>Domain</th>
                          <th>Severity</th>
                          <th>Permission A</th>
                          <th>Permission B</th>
                          <th>Risk description</th>
                          <th>Runtime control / mitigation</th>
                        </tr>
                      </thead>
                      <tbody>
                        {rules.map((r) => (
                          <tr key={r.code}>
                            <td className="mono">
                              <strong>{r.code}</strong>
                            </td>
                            <td>{r.domain}</td>
                            <td>
                              <Badge tone={severityTone(r.severity)}>{r.severity}</Badge>
                            </td>
                            <td className="mono small">{r.permissionA}</td>
                            <td className="mono small">{r.permissionB}</td>
                            <td>{r.description}</td>
                            <td className="small muted">{r.mitigation}</td>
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
