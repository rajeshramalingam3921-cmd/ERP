"use client";
import { useCompany } from "@/lib/company";
import { dateTime, words } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import { Alert, Badge, Button, Loading, PageHeader } from "@/components/ui";
import { useT } from "@/lib/i18n";

type BackupState = "Healthy" | "Stale" | "Unknown" | "NotConfigured";
type Health = {
  overall: "Healthy" | "Degraded" | "Unhealthy"; version: string; environment: string; serverTime: string; startedAt: string;
  checks: { name: string; status: string; description: string | null }[];
  database: { connected: boolean; serverVersion: string | null; size: string | null; appliedMigrations: number; lastMigration: string | null; pendingMigrations: string[]; integrityGuards: number };
  serverDetails: boolean;
  backup: {
    status: BackupState; lastBackupAt: string | null; lastRestoreDrillAt: string | null; explanation: string; restoreDrillStatus: BackupState;
    lastOffsiteCopyAt: string | null; offsiteCopyStatus: BackupState;
  };
};
const CHECK_LABEL: Record<string, string> = {
  database: "Database", migrations: "Migrations", storage: "File storage", notification_worker: "Notification worker", email_outbox: "E-mail outbox",
};
const tone = (s: string) => (s === "Healthy" ? "good" : s === "Degraded" || s === "Stale" ? "warn" : s === "Unknown" ? "neutral" : "bad");

export default function SystemHealthPage() {
  const tl = useT();
  const c = useCompany();
  const { data: h, error, loading, reload } = useApi<Health>(`${c.base}/system/health`, { written: true });
  const when = (at: string | null, status: BackupState) => status === "NotConfigured" ? tl("Not configured")
    : <>{at ? dateTime(at) : tl("Unknown")}{status === "Stale" && <>{" "}<Badge tone={tone(status)}>{status}</Badge></>}</>;
  return (
    <>
      <PageHeader title="System health" subtitle="Live checks of this server, its database and backups. Values the server cannot see are shown as unknown."
        actions={<Button busy={loading} onClick={() => void reload()}>{tl("Check again")}</Button>} />
      <Alert>{error}</Alert>
      {loading && !h ? <Loading /> : h && <>
        <div className="grid grid-4">
          <div className="stat card"><div className="stat-label">{tl("Overall")}</div><div className="stat-value"><Badge tone={tone(h.overall)}>{h.overall}</Badge></div></div>
          <div className="stat card"><div className="stat-label">{tl("Database")}</div><div className="stat-value"><Badge tone={h.database.connected ? "good" : "bad"}>{h.database.connected ? tl("Connected") : tl("Not reachable")}</Badge></div></div>
          <div className="stat card"><div className="stat-label">{tl("Backups")}</div><div className="stat-value"><Badge tone={tone(h.backup.status)}>{words(h.backup.status)}</Badge></div></div>
          <div className="stat card"><div className="stat-label">{tl("Integrity guards")}</div><div className="stat-value">{h.database.integrityGuards}</div></div>
        </div>
        <div className="card">
          <h3>{tl("Service checks")}</h3>
          <div className="table-wrap"><table><thead><tr><th>{tl("Check")}</th><th>{tl("Status")}</th><th>{tl("Detail")}</th></tr></thead>
            <tbody>{h.checks.map((x) => <tr key={x.name}><td>{tl(CHECK_LABEL[x.name] ?? x.name)}</td><td><Badge tone={tone(x.status)}>{x.status}</Badge></td><td className="small">{x.description ? tl(x.description) : ""}</td></tr>)}</tbody></table></div>
        </div>
        {!h.serverDetails && <Alert kind="info">{tl("The server and database are shared by every company on this installation, so their versions, size and migrations are shown only to system administrators.")}</Alert>}
        {h.serverDetails && <div className="card">
          <h3>{tl("Database")}</h3>
          <dl className="form-grid">
            <div><dt>{tl("Server")}</dt><dd>{tl("PostgreSQL {serverVersion}", { serverVersion: h.database.serverVersion ?? "—" })}</dd></div>
            <div><dt>{tl("Size")}</dt><dd>{h.database.size ?? "—"}</dd></div>
            <div><dt>{tl("Migrations applied")}</dt><dd>{h.database.appliedMigrations}</dd></div>
            <div><dt>{tl("Latest migration")}</dt><dd className="mono small">{h.database.lastMigration ?? "—"}</dd></div>
            <div><dt>{tl("Pending migrations")}</dt><dd>{h.database.pendingMigrations.length ? <Badge tone="warn">{h.database.pendingMigrations.length}</Badge> : tl("None")}</dd></div>
          </dl>
          <p className="small muted">{tl("Integrity guards are database triggers that stop posted and final records from being changed or deleted, even outside the app.")}</p>
        </div>}
        <div className="card">
          <h3>{tl("Backups")}</h3>
          <dl className="form-grid">
            <div><dt>{tl("Last backup")}</dt><dd>{when(h.backup.lastBackupAt, h.backup.status)}</dd></div>
            <div><dt>{tl("Last verified restore drill")}</dt><dd>{when(h.backup.lastRestoreDrillAt, h.backup.restoreDrillStatus)}</dd></div>
            <div><dt>{tl("Last copy outside this server")}</dt><dd>{when(h.backup.lastOffsiteCopyAt, h.backup.offsiteCopyStatus)}</dd></div>
          </dl>
          <p>{tl(h.backup.explanation)}</p>
        </div>
        {h.serverDetails && <p className="small muted">{tl("Version {version}", { version: h.version })}{" "}· {h.environment}{" "}· {tl("server running since {startedAt}", { startedAt: dateTime(h.startedAt) })}{" "}· {tl("checked {serverTime}", { serverTime: dateTime(h.serverTime) })}</p>}
      </>}
    </>
  );
}
