"use client";
import { INCIDENT_KIND_LABEL, localToIso, type EhsLookups, type IncidentKind, type IncidentSeverity } from "@/lib/ehsTypes";
import { Field } from "@/components/ui";
import { useT } from "@/lib/i18n";

export type IncidentForm = {
  branchId: string; kind: IncidentKind; severity: IncidentSeverity; occurredAt: string; title: string; description: string; location: string;
  immediateAction: string; employeeId: string; equipmentId: string; injuryNature: string; bodyPart: string; lostTime: boolean; lostDays: string;
  reportable: boolean; authorityReference: string;
};

export const incidentBody = (f: IncidentForm) => {
  const injury = f.kind === "Injury";
  return {
    branchId: f.branchId, kind: f.kind, severity: f.severity, occurredAt: localToIso(f.occurredAt), title: f.title, description: f.description || null,
    location: f.location || null, immediateAction: f.immediateAction || null, employeeId: f.employeeId || null, equipmentId: f.equipmentId || null,
    injuryNature: injury ? f.injuryNature || null : null, bodyPart: injury ? f.bodyPart || null : null, lostTime: injury && f.lostTime,
    lostDays: injury && f.lostTime ? Number(f.lostDays || "0") : 0, reportable: f.reportable, authorityReference: f.authorityReference || null,
  };
};

/** The incident fields, shared by the report form and the edit form on the incident page. */
export function IncidentFields({ f, set, lookups, branches, fixedBranch }: {
  f: IncidentForm; set: (p: Partial<IncidentForm>) => void; lookups: EhsLookups | null; branches: { id: string; name: string }[]; fixedBranch?: boolean;
}) {
  const tl = useT();
  const injury = f.kind === "Injury";
  return (
    <div className="form-grid">
      <Field label="Branch"><select aria-label={tl("Branch")} value={f.branchId} disabled={fixedBranch} onChange={(e) => set({ branchId: e.target.value })}>
        {branches.map((b) => <option key={b.id} value={b.id}>{b.name}</option>)}</select></Field>
      <Field label="Type"><select aria-label={tl("Type")} value={f.kind} onChange={(e) => set({ kind: e.target.value as IncidentKind })}>
        {Object.entries(INCIDENT_KIND_LABEL).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</select></Field>
      <Field label="Severity"><select aria-label={tl("Severity")} value={f.severity} onChange={(e) => set({ severity: e.target.value as IncidentSeverity })}>
        {["Minor", "Moderate", "Major", "Fatal"].map((s) => <option key={s} value={s}>{tl(s)}</option>)}</select></Field>
      <Field label="When it happened"><input aria-label={tl("When it happened")} type="datetime-local" value={f.occurredAt} onChange={(e) => set({ occurredAt: e.target.value })} /></Field>
      <Field label="Title" required wide><input aria-label={tl("Title")} value={f.title} maxLength={200} onChange={(e) => set({ title: e.target.value })} /></Field>
      <Field label="What happened" wide><textarea aria-label={tl("What happened")} value={f.description} maxLength={4000} rows={3} onChange={(e) => set({ description: e.target.value })} /></Field>
      <Field label="Location"><input aria-label={tl("Location")} value={f.location} maxLength={200} onChange={(e) => set({ location: e.target.value })} /></Field>
      <Field label="Immediate action taken"><input aria-label={tl("Immediate action")} value={f.immediateAction} maxLength={2000} onChange={(e) => set({ immediateAction: e.target.value })} /></Field>
      <Field label="Employee involved"><select aria-label={tl("Employee")} value={f.employeeId} onChange={(e) => set({ employeeId: e.target.value })}>
        <option value="">{tl("None / not an employee")}</option>{(lookups?.employees ?? []).map((x) => <option key={x.id} value={x.id}>{x.code} · {x.name}</option>)}</select></Field>
      <Field label="Equipment"><select aria-label={tl("Equipment")} value={f.equipmentId} onChange={(e) => set({ equipmentId: e.target.value })}>
        <option value="">{tl("None")}</option>{(lookups?.equipment ?? []).map((x) => <option key={x.id} value={x.id}>{x.code} · {x.name}</option>)}</select></Field>
      {injury && (
        <>
          <Field label="Nature of injury"><input aria-label={tl("Nature of injury")} value={f.injuryNature} maxLength={200} onChange={(e) => set({ injuryNature: e.target.value })} /></Field>
          <Field label="Body part"><input aria-label={tl("Body part")} value={f.bodyPart} maxLength={100} onChange={(e) => set({ bodyPart: e.target.value })} /></Field>
          <Field label="Lost time"><label className="check"><input type="checkbox" checked={f.lostTime} onChange={(e) => set({ lostTime: e.target.checked })} />{" "}{tl("Off work at least one shift after the day")}</label></Field>
          {f.lostTime && <Field label="Lost days"><input aria-label={tl("Lost days")} inputMode="numeric" value={f.lostDays} onChange={(e) => set({ lostDays: e.target.value.replace(/\D/g, "") })} /></Field>}
        </>
      )}
      <Field label="Reportable"><label className="check"><input type="checkbox" checked={f.reportable} onChange={(e) => set({ reportable: e.target.checked })} />{" "}{tl("Must be notified to the authorities")}</label></Field>
      {f.reportable && <Field label="Authority reference" hint="Needed before closing"><input aria-label={tl("Authority reference")} value={f.authorityReference} maxLength={100} onChange={(e) => set({ authorityReference: e.target.value })} /></Field>}
    </div>
  );
}
