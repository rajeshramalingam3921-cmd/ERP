"use client";
import Link from "@/components/Link";
import { useState } from "react";
import { api } from "@/lib/api";
import { useAuth } from "@/lib/auth";
import { useCompany } from "@/lib/company";
import { dateTime, money } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { CompanyUser, PermissionInfo, Role, UserSession } from "@/lib/types";
import { SessionTable } from "@/components/sessions";
import { Alert, Badge, Button, Field, Loading, Modal, PageHeader, Tabs } from "@/components/ui";
import { ResetTwoFactorModal, useMemberTwoFactor } from "@/components/security";

type Grant = { roleId: string; branchId: string };

export default function UsersPage() {
  const c = useCompany();
  const [tab, setTab] = useState<"users" | "roles">("users");
  return (
    <>
      <PageHeader
        title="Users and roles"
        subtitle="Access is granted per company, optionally limited to a branch. Permissions are enforced by the server."
        actions={(c.has("users.view") || c.has("audit.view")) ? <Link href={`${c.path}/sod-audit`}><Button>Segregation of duties audit</Button></Link> : undefined}
      />
      <Tabs value={tab} onChange={setTab} tabs={[{ id: "users", label: "Users" }, { id: "roles", label: "Roles & permissions" }]} />
      {tab === "users" ? <UsersTab /> : <RolesTab />}
    </>
  );
}

function GrantsEditor({ grants, setGrants, roles }: { grants: Grant[]; setGrants: (g: Grant[]) => void; roles: Role[] }) {
  const c = useCompany();
  return (
    <div className="stack">
      {grants.map((g, i) => (
        <div className="row gap-sm" key={i}>
          <select aria-label="Role" value={g.roleId} onChange={(e) => setGrants(grants.map((x, j) => (j === i ? { ...x, roleId: e.target.value } : x)))}>
            <option value="">Select role…</option>{roles.map((r) => <option key={r.id} value={r.id}>{r.name}</option>)}
          </select>
          <select aria-label="Branch" value={g.branchId} onChange={(e) => setGrants(grants.map((x, j) => (j === i ? { ...x, branchId: e.target.value } : x)))}>
            <option value="">All branches</option>{c.branches.map((b) => <option key={b.id} value={b.id}>{b.code} only</option>)}
          </select>
          <button className="icon-btn" aria-label="Remove role" disabled={grants.length <= 1} onClick={() => setGrants(grants.filter((_, j) => j !== i))}>✕</button>
        </div>
      ))}
      <div><Button variant="ghost" onClick={() => setGrants([...grants, { roleId: "", branchId: "" }])}>+ Add role</Button></div>
    </div>
  );
}

function UsersTab() {
  const c = useCompany();
  const { me } = useAuth();
  const users = useApi<CompanyUser[]>(`${c.base}/users`);
  const roles = useApi<Role[]>(`${c.base}/roles`);
  const [add, setAdd] = useState<{ email: string; fullName: string; initialPassword: string; grants: Grant[] } | null>(null);
  const [editRoles, setEditRoles] = useState<{ user: CompanyUser; grants: Grant[] } | null>(null);
  const [remove, setRemove] = useState<CompanyUser | null>(null);
  const [devices, setDevices] = useState<CompanyUser | null>(null);
  const [resetTwoFactor, setResetTwoFactor] = useState<CompanyUser | null>(null);
  const twoFactor = useMemberTwoFactor();
  const act = useAction();
  const can = c.has("users.manage");
  const toBody = (g: Grant[]) => g.filter((x) => x.roleId).map((x) => ({ roleId: x.roleId, branchId: x.branchId || null }));
  const branch = (id: string | null) => (id ? c.branches.find((b) => b.id === id)?.code : null);

  return (
    <div className="card">
      <div className="card-head"><h2>Users with access to {c.company.name}</h2>
        {can && <Button variant="primary" onClick={() => { act.setError(null); setAdd({ email: "", fullName: "", initialPassword: "", grants: [{ roleId: "", branchId: "" }] }); }}>Add user</Button>}</div>
      <Alert>{users.error}</Alert>
      {users.loading && !users.data ? <Loading /> : (
        <div className="table-wrap"><table>
          <thead><tr><th>Name</th><th>Email</th><th>Roles</th><th>Two-factor</th><th>Last sign-in</th><th /></tr></thead>
          <tbody>{users.data?.map((u) => (
            <tr key={u.id}>
              <td>{u.fullName} {!u.isActive && <Badge tone="bad">Inactive</Badge>}</td><td>{u.email}</td>
              <td>{u.roles.map((r, i) => <span key={i}><Badge tone="info">{r.roleName}{branch(r.branchId) ? ` · ${branch(r.branchId)}` : ""}</Badge> </span>)}</td>
              <td>{twoFactor.byUser.get(u.id)?.enabled ? <Badge tone="good">On</Badge> : <Badge>Off</Badge>}</td>
              <td className="muted small">{dateTime(u.lastLoginAt) || "Never"}</td>
              <td className="num"><Button variant="ghost" onClick={() => setDevices(u)}>Devices</Button>{can && <>
                <Button variant="ghost" onClick={() => { act.setError(null); setEditRoles({ user: u, grants: u.roles.map((r) => ({ roleId: r.roleId, branchId: r.branchId ?? "" })) }); }}>Roles</Button>
                {u.id !== me?.user.id && twoFactor.byUser.get(u.id)?.enabled && <Button variant="ghost" onClick={() => setResetTwoFactor(u)}>Reset two-factor</Button>}
                {u.id !== me?.user.id && <Button variant="ghost" onClick={() => { act.setError(null); setRemove(u); }}>Remove</Button>}
              </>}</td>
            </tr>
          ))}</tbody>
        </table></div>
      )}
      <Modal title="Add user" open={!!add} onClose={() => setAdd(null)}
        footer={<><Button onClick={() => setAdd(null)}>Cancel</Button><Button variant="primary" busy={act.busy} disabled={!add?.email || !add?.fullName} onClick={() => void act.run(async () => {
          await api(`${c.base}/users`, { method: "POST", body: { email: add!.email, fullName: add!.fullName, initialPassword: add!.initialPassword || null, roles: toBody(add!.grants) } });
          await users.reload(); setAdd(null);
        })}>Add user</Button></>}>
        {add && <><Alert>{act.error}</Alert><div className="form-grid">
          <Field label="Full name"><input value={add.fullName} onChange={(e) => setAdd({ ...add, fullName: e.target.value })} /></Field>
          <Field label="Email"><input type="email" value={add.email} onChange={(e) => setAdd({ ...add, email: e.target.value })} /></Field>
          <Field label="Initial password" hint="Min 10 chars incl. 3 of: lower, upper, digit, symbol. Not needed if the user already has an account." wide>
            <input type="password" autoComplete="new-password" value={add.initialPassword} onChange={(e) => setAdd({ ...add, initialPassword: e.target.value })} /></Field>
          <Field label="Roles" wide><GrantsEditor grants={add.grants} setGrants={(g) => setAdd({ ...add, grants: g })} roles={roles.data ?? []} /></Field>
        </div></>}
      </Modal>
      <Modal title={`Roles for ${editRoles?.user.fullName ?? ""}`} open={!!editRoles} onClose={() => setEditRoles(null)}
        footer={<><Button onClick={() => setEditRoles(null)}>Cancel</Button><Button variant="primary" busy={act.busy} onClick={() => void act.run(async () => {
          await api(`${c.base}/users/${editRoles!.user.id}/roles`, { method: "PUT", body: { roles: toBody(editRoles!.grants) } });
          await users.reload(); setEditRoles(null);
        })}>Save</Button></>}>
        {editRoles && <><Alert>{act.error}</Alert><GrantsEditor grants={editRoles.grants} setGrants={(g) => setEditRoles({ ...editRoles, grants: g })} roles={roles.data ?? []} /></>}
      </Modal>
      {resetTwoFactor && <ResetTwoFactorModal user={resetTwoFactor} onClose={() => setResetTwoFactor(null)} onDone={() => { setResetTwoFactor(null); void twoFactor.reload(); }} />}
      {devices && <DevicesModal user={devices} canManage={can && devices.id !== me?.user.id} onClose={() => setDevices(null)} />}
      <Modal title="Remove access" open={!!remove} onClose={() => setRemove(null)}
        footer={<><Button onClick={() => setRemove(null)}>Cancel</Button><Button variant="danger" busy={act.busy} onClick={() => void act.run(async () => {
          await api(`${c.base}/users/${remove!.id}`, { method: "DELETE" }); await users.reload(); setRemove(null);
        })}>Remove access</Button></>}>
        <Alert>{act.error}</Alert>
        <p><strong>{remove?.fullName}</strong> will lose all access to {c.company.name} immediately and be signed out. Their past entries remain unchanged.</p>
      </Modal>
    </div>
  );
}

function RolesTab() {
  const c = useCompany();
  const roles = useApi<Role[]>(`${c.base}/roles`);
  const catalog = useApi<PermissionInfo[]>("/api/v1/permissions");
  const [edit, setEdit] = useState<{ id: string | null; name: string; description: string; approvalLimit: string; permissions: string[] } | null>(null);
  const act = useAction();
  const can = c.has("roles.manage");
  return (
    <div className="card">
      <div className="card-head"><h2>Roles</h2>{can && <Button variant="primary" onClick={() => { act.setError(null); setEdit({ id: null, name: "", description: "", approvalLimit: "", permissions: [] }); }}>New role</Button>}</div>
      {roles.loading && !roles.data ? <Loading /> : (
        <div className="table-wrap"><table>
          <thead><tr><th>Role</th><th>Approval limit</th><th>Permissions</th><th /></tr></thead>
          <tbody>{roles.data?.map((r) => (
            <tr key={r.id}>
              <td><strong>{r.name}</strong>{r.isSystem && <> <Badge>System</Badge></>}<div className="muted small">{r.description}</div></td>
              <td>{r.permissions.includes("journal.approve") ? (r.approvalLimit === null ? "Unlimited" : `₹${money(r.approvalLimit)}`) : "—"}</td>
              <td className="small muted">{r.permissions.join(", ")}</td>
              <td className="num">{can && !r.isSystem && <Button variant="ghost" onClick={() => { act.setError(null); setEdit({ id: r.id, name: r.name, description: r.description ?? "", approvalLimit: r.approvalLimit?.toString() ?? "", permissions: r.permissions }); }}>Edit</Button>}</td>
            </tr>
          ))}</tbody>
        </table></div>
      )}
      <Modal title={edit?.id ? "Edit role" : "New role"} open={!!edit} onClose={() => setEdit(null)} size="lg"
        footer={<><Button onClick={() => setEdit(null)}>Cancel</Button><Button variant="primary" busy={act.busy} disabled={!edit?.name} onClick={() => void act.run(async () => {
          const body = { name: edit!.name, description: edit!.description || null, approvalLimit: edit!.approvalLimit === "" ? null : Number(edit!.approvalLimit), permissions: edit!.permissions };
          await api(edit!.id ? `${c.base}/roles/${edit!.id}` : `${c.base}/roles`, { method: edit!.id ? "PUT" : "POST", body });
          await roles.reload(); setEdit(null);
        })}>Save role</Button></>}>
        {edit && <><Alert>{act.error}</Alert><div className="form-grid">
          <Field label="Name"><input value={edit.name} onChange={(e) => setEdit({ ...edit, name: e.target.value })} /></Field>
          <Field label="Journal approval limit (₹)" hint="Blank = unlimited"><input inputMode="decimal" value={edit.approvalLimit} onChange={(e) => setEdit({ ...edit, approvalLimit: e.target.value })} /></Field>
          <Field label="Description" wide><input value={edit.description} onChange={(e) => setEdit({ ...edit, description: e.target.value })} /></Field>
          <div className="field wide"><span className="field-label">Permissions</span>
            <div className="form-grid" style={{ gap: 8 }}>
              {catalog.data?.map((p) => (
                <label key={p.code} className="check" style={{ alignItems: "flex-start" }}>
                  <input type="checkbox" checked={edit.permissions.includes(p.code)} onChange={(e) => setEdit({ ...edit, permissions: e.target.checked ? [...edit.permissions, p.code] : edit.permissions.filter((x) => x !== p.code) })} />
                  <span><span className="mono">{p.code}</span><div className="muted small">{p.description}</div></span>
                </label>
              ))}
            </div>
          </div>
        </div></>}
      </Modal>
    </div>
  );
}

function DevicesModal({ user, canManage, onClose }: { user: CompanyUser; canManage: boolean; onClose: () => void }) {
  const c = useCompany();
  const sessions = useApi<UserSession[]>(`${c.base}/users/${user.id}/sessions`);
  const act = useAction();
  const [done, setDone] = useState<string | null>(null);
  const revokeAll = () => void act.run(async () => {
    const r = await api<{ revoked: number }>(`${c.base}/users/${user.id}/sessions/revoke`, { method: "POST" });
    setDone(`Signed ${user.fullName} out of ${r.revoked} ${r.revoked === 1 ? "device" : "devices"}.`);
    await sessions.reload();
  });
  return (
    <Modal title={`Signed-in devices: ${user.fullName}`} open onClose={onClose} size="lg"
      footer={<><Button onClick={onClose}>Close</Button>
        {canManage && (sessions.data?.length ?? 0) > 0 && <Button variant="danger" busy={act.busy} onClick={revokeAll}>Sign out of all devices</Button>}</>}>
      <p className="muted small">Signing out ends every browser and app session of this user at once (in all companies they use). Use it for a lost phone or a suspected compromise; their access and roles stay as they are.</p>
      <Alert>{sessions.error ?? act.error}</Alert>
      {done && <Alert kind="success">{done}</Alert>}
      {sessions.loading && !sessions.data ? <Loading /> : <SessionTable sessions={sessions.data ?? []} />}
    </Modal>
  );
}
