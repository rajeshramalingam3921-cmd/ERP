"use client";
import Link from "@/components/Link";
import { useRouter } from "next/navigation";
import { useEffect, useState } from "react";
import { api, qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { Designation, Employee } from "@/lib/hrTypes";
import type { Paged } from "@/lib/types";
import { defaultBranchId } from "@/components/purchasing";
import { EmployeeFields, employeeBody, type EmployeeForm } from "@/components/EmployeeForm";
import { Alert, Badge, Button, Empty, Field, Loading, Modal, PageHeader, Pagination, StatusBadge } from "@/components/ui";
import { todayIso } from "@/lib/format";

export default function EmployeesPage() {
  const c = useCompany();
  const router = useRouter();
  const [search, setSearch] = useState("");
  const [debounced, setDebounced] = useState("");
  const [status, setStatus] = useState("Active");
  const [branchId, setBranchId] = useState("");
  const [page, setPage] = useState(1);
  const [adding, setAdding] = useState(false);
  const [designations, setDesignations] = useState(false);
  const blank: EmployeeForm = {
    branchId: defaultBranchId(c.branches), code: "", name: "", departmentId: "", designationId: "", managerId: "", employmentType: "Permanent",
    dateOfJoining: todayIso(), confirmationDate: "", workEmail: "", workPhone: "",
  };
  const [f, setF] = useState<EmployeeForm>(blank);
  const act = useAction();
  useEffect(() => { const t = setTimeout(() => setDebounced(search), 300); return () => clearTimeout(t); }, [search]);
  useEffect(() => setPage(1), [debounced, status, branchId]);
  const { data, error, loading } = useApi<Paged<Employee>>(`${c.base}/employees${qs({ search: debounced, status, branchId, page, pageSize: 25 })}`);
  const { data: managers } = useApi<Paged<Employee>>(adding ? `${c.base}/employees?status=Active&pageSize=200` : null);
  const canManage = c.has("hr.manage");
  const branchName = (id: string) => c.branches.find((b) => b.id === id)?.name ?? "";

  const save = () => {
    if (!f.code.trim() || !f.name.trim()) { act.setError("Code and name are required."); return; }
    void act.run(async () => {
      const e = await api<Employee>(`${c.base}/employees`, { method: "POST", body: employeeBody(f) });
      router.push(`${c.path}/employees/${e.id}`);
    });
  };

  return (
    <>
      <PageHeader title="Employees" subtitle="Employee directory, joining and exits. Personal and salary details are shown only to users allowed to see them."
        actions={canManage && <>
          <Button onClick={() => setDesignations(true)}>Designations</Button>
          <Button variant="primary" onClick={() => { setF(blank); act.setError(null); setAdding(true); }}>New employee</Button>
        </>} />
      <div className="filters">
        <Field label="Search"><input type="search" placeholder="Name, code or email" value={search} onChange={(e) => setSearch(e.target.value)} /></Field>
        <Field label="Status"><select value={status} onChange={(e) => setStatus(e.target.value)}><option value="Active">Active</option><option value="Exited">Exited</option><option value="">All</option></select></Field>
        <Field label="Branch"><select value={branchId} onChange={(e) => setBranchId(e.target.value)}><option value="">All branches</option>{c.branches.map((b) => <option key={b.id} value={b.id}>{b.name}</option>)}</select></Field>
      </div>
      <Alert>{error}</Alert>
      <div className="card">
        {loading && !data ? <Loading /> : !data || data.items.length === 0 ? <Empty title="No employees found." /> : (
          <>
            <div className="table-wrap"><table>
              <thead><tr><th>Code</th><th>Name</th><th>Designation</th><th>Department</th><th>Branch</th><th>Type</th><th>Joined</th><th>Status</th></tr></thead>
              <tbody>{data.items.map((e) => (
                <tr key={e.id}>
                  <td className="mono"><Link href={`${c.path}/employees/${e.id}`}>{e.code}</Link></td>
                  <td>{e.name}</td>
                  <td>{e.designationName ?? <span className="muted">—</span>}</td>
                  <td>{e.departmentName ?? <span className="muted">—</span>}</td>
                  <td>{branchName(e.branchId)}</td>
                  <td>{e.employmentType}</td>
                  <td>{date(e.dateOfJoining)}</td>
                  <td><StatusBadge status={e.status} />{e.exitDate && <div className="muted small">{date(e.exitDate)}</div>}</td>
                </tr>
              ))}</tbody>
            </table></div>
            <Pagination page={data.page} pageSize={data.pageSize} total={data.total} onPage={setPage} />
          </>
        )}
      </div>

      <Modal title="New employee" open={adding} onClose={() => setAdding(false)} size="lg"
        footer={<><Button onClick={() => setAdding(false)}>Cancel</Button><Button variant="primary" busy={act.busy} onClick={save}>Create employee</Button></>}>
        <Alert>{act.error}</Alert>
        <EmployeeFields f={f} setF={setF} managers={managers?.items ?? []} />
        <p className="muted small">Personal, statutory and bank details are added on the employee&apos;s page by users with access to personal information.</p>
      </Modal>
      {designations && <DesignationsModal onClose={() => setDesignations(false)} />}
    </>
  );
}

function DesignationsModal({ onClose }: { onClose: () => void }) {
  const c = useCompany();
  const { data, reload } = useApi<Designation[]>(`${c.base}/designations`);
  const [code, setCode] = useState("");
  const [name, setName] = useState("");
  const act = useAction();
  const add = () => void act.run(async () => {
    await api(`${c.base}/designations`, { method: "POST", body: { code: code.trim(), name: name.trim(), isActive: true } });
    setCode(""); setName(""); await reload();
  });
  const toggle = (d: Designation) => void act.run(async () => {
    await api(`${c.base}/designations/${d.id}`, { method: "PUT", body: { code: d.code, name: d.name, isActive: !d.isActive } });
    await reload();
  });
  return (
    <Modal title="Designations" open onClose={onClose} footer={<Button onClick={onClose}>Close</Button>}>
      <Alert>{act.error}</Alert>
      <div className="row gap-sm" style={{ alignItems: "flex-end" }}>
        <Field label="Designation code"><input value={code} onChange={(e) => setCode(e.target.value)} maxLength={20} /></Field>
        <Field label="Designation name"><input value={name} onChange={(e) => setName(e.target.value)} maxLength={200} /></Field>
        <Button variant="primary" busy={act.busy} disabled={!code.trim() || !name.trim()} onClick={add}>Add</Button>
      </div>
      <div className="table-wrap" style={{ marginTop: 12 }}><table>
        <thead><tr><th>Code</th><th>Name</th><th>Status</th><th /></tr></thead>
        <tbody>{(data ?? []).map((d) => (
          <tr key={d.id}><td className="mono">{d.code}</td><td>{d.name}</td><td>{d.isActive ? <Badge tone="good">Active</Badge> : <Badge>Inactive</Badge>}</td>
            <td><Button variant="ghost" onClick={() => toggle(d)}>{d.isActive ? "Deactivate" : "Activate"}</Button></td></tr>
        ))}</tbody>
      </table></div>
    </Modal>
  );
}
