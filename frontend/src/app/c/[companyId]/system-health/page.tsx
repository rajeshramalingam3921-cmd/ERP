"use client";
import { useCompany } from "@/lib/company";
import { dateTime } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import { Alert, Badge, Button, Loading, PageHeader } from "@/components/ui";

type Health = {
  overall: "Healthy" | "Degraded" | "Unhealthy"; version: string; environment: string; serverTime: string; startedAt: string;
  checks: { name: string; status: string; description: string | null }[];
  database: { connected: boolean; serverVersion: string | null; size: string | null; appliedMigrations: number; lastMigration: string | null; pendingMigrations: string[]; integrityGuards: number };
  serverDetails: boolean;
  backup: { status: "Healthy" | "Stale" | "Unknown"; lastBackupAt: string | null; lastRestoreDrillAt: string | null; explanation: string };
};
const tone = (s: string) => (s === "Healthy" ? "good" : s === "Degraded" || s === "Stale" ? "warn" : s === "Unknown" ? "neutral" : "bad");

export default function SystemHealthPage() {
  const c = useCompany();
  const { data: h, error, loading, reload } = useApi<Health>(`${c.base}/system/health`);
  return (
    <>
      <PageHeader title="System health" subtitle="Live checks of this server, its database and backups. Values the server cannot see are shown as unknown."
        actions={<Button busy={loading} onClick={() => void reload()}>Check again</Button>} />
      <Alert>{error}</Alert>
      {loading && !h ? <Loading /> : h && <>
        <div className="grid grid-4">
          <div className="stat card"><div className="stat-label">Overall</div><div className="stat-value"><Badge tone={tone(h.overall)}>{h.overall}</Badge></div></div>
          <div className="stat card"><div className="stat-label">Database</div><div className="stat-value"><Badge tone={h.database.connected ? "good" : "bad"}>{h.database.connected ? "Connected" : "Not reachable"}</Badge></div></div>
          <div className="stat card"><div className="stat-label">Backups</div><div className="stat-value"><Badge tone={tone(h.backup.status)}>{h.backup.status}</Badge></div></div>
          <div className="stat card"><div className="stat-label">Integrity guards</div><div className="stat-value">{h.database.integrityGuards}</div></div>
        </div>
        <div className="card">
          <h3>Service checks</h3>
          <div className="table-wrap"><table><thead><tr><th>Check</th><th>Status</th><th>Detail</th></tr></thead>
            <tbody>{h.checks.map((x) => <tr key={x.name}><td>{x.name}</td><td><Badge tone={tone(x.status)}>{x.status}</Badge></td><td className="small">{x.description ?? ""}</td></tr>)}</tbody></table></div>
        </div>
        {!h.serverDetails && <Alert kind="info">The server and database are shared by every company on this installation, so their versions, size and migrations are shown only to system administrators.</Alert>}
        {h.serverDetails && <div className="card">
          <h3>Database</h3>
          <dl className="form-grid">
            <div><dt>Server</dt><dd>PostgreSQL {h.database.serverVersion ?? "—"}</dd></div>
            <div><dt>Size</dt><dd>{h.database.size ?? "—"}</dd></div>
            <div><dt>Migrations applied</dt><dd>{h.database.appliedMigrations}</dd></div>
            <div><dt>Latest migration</dt><dd className="mono small">{h.database.lastMigration ?? "—"}</dd></div>
            <div><dt>Pending migrations</dt><dd>{h.database.pendingMigrations.length ? <Badge tone="warn">{h.database.pendingMigrations.length}</Badge> : "None"}</dd></div>
          </dl>
          <p className="small muted">Integrity guards are database triggers that stop posted and final records from being changed or deleted, even outside the app.</p>
        </div>}
        <div className="card">
          <h3>Backups</h3>
          <dl className="form-grid">
            <div><dt>Last backup</dt><dd>{h.backup.lastBackupAt ? dateTime(h.backup.lastBackupAt) : "Unknown"}</dd></div>
            <div><dt>Last verified restore drill</dt><dd>{h.backup.lastRestoreDrillAt ? dateTime(h.backup.lastRestoreDrillAt) : "Unknown"}</dd></div>
          </dl>
          <p>{h.backup.explanation}</p>
        </div>
        {h.serverDetails && <p className="small muted">Version {h.version} · {h.environment} · server running since {dateTime(h.startedAt)} · checked {dateTime(h.serverTime)}</p>}
      </>}
    </>
  );
}
