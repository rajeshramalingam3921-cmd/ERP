"use client";
import { useState } from "react";
import { api, qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, dateTime, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { ACTIVITY_KINDS, type AccountRow, type Activity, type ActivityKind, type Contact } from "@/lib/phase3bTypes";
import { Alert, Badge, Button, Empty, Field, Loading, Modal, PageHeader, Tabs } from "@/components/ui";
import { useT } from "@/lib/i18n";

type Tab = "accounts" | "followups";

/** 13 CRM accounts: customers with their contacts, logged activities and follow-ups. */
export default function CrmAccountsPage() {
  const tl = useT();
  const c = useCompany();
  const [tab, setTab] = useState<Tab>("accounts");
  const [search, setSearch] = useState("");
  const accounts = useApi<AccountRow[]>(`${c.base}/crm/accounts${qs({ search: search.trim() || undefined })}`);
  const followUps = useApi<Activity[]>(tab === "followups" ? `${c.base}/crm/activities?openFollowUps=true` : null);
  const [selected, setSelected] = useState<AccountRow | null>(null);

  return (
    <>
      <PageHeader title="Accounts & contacts" subtitle="Contacts at each customer, every call, meeting and visit, and the follow-ups still to do" />
      <Tabs tabs={[{ id: "accounts", label: "Accounts" }, { id: "followups", label: "Open follow-ups" }]} value={tab} onChange={setTab} />
      {tab === "accounts" && (
        <>
          <div className="filters"><input aria-label={tl("Search accounts")} placeholder={tl("Search by name or code")} value={search} onChange={(e) => setSearch(e.target.value)} /></div>
          <Alert>{accounts.error}</Alert>
          {accounts.loading && !accounts.data ? <Loading /> : !accounts.data?.length ? <Empty title="No customers found." /> : (
            <div className="card"><div className="table-wrap"><table data-testid="crm-accounts">
              <thead><tr><th>{tl("Customer")}</th><th>{tl("Primary contact")}</th><th className="num">{tl("Contacts")}</th><th>{tl("Last activity")}</th><th>{tl("Next follow-up")}</th><th /></tr></thead>
              <tbody>{accounts.data.map((a) => (
                <tr key={a.customerId}>
                  <td><span className="mono">{a.code}</span> {a.name}</td><td>{a.primaryContact ?? <span className="muted">{tl("None")}</span>}</td>
                  <td className="num">{a.contacts}</td><td>{a.lastActivityAt ? dateTime(a.lastActivityAt) : <span className="muted">{tl("Never")}</span>}</td>
                  <td>{a.nextFollowUp ? date(a.nextFollowUp) : ""}{a.overdueFollowUps > 0 && <> <Badge tone="bad">{tl("{overdueFollowUps} overdue", { overdueFollowUps: a.overdueFollowUps })}</Badge></>}</td>
                  <td><Button variant="ghost" onClick={() => setSelected(a)}>{tl("Open account")}</Button></td>
                </tr>))}</tbody>
            </table></div></div>
          )}
        </>
      )}
      {tab === "followups" && (
        <>
          <Alert>{followUps.error}</Alert>
          {followUps.loading && !followUps.data ? <Loading /> : !followUps.data?.length ? <Empty title="No open follow-ups." /> : (
            <ActivityTable rows={followUps.data} showCustomer onChanged={() => { followUps.reload(); accounts.reload(); }} />
          )}
        </>
      )}
      {selected && <AccountModal account={selected} onClose={() => { setSelected(null); accounts.reload(); }} />}
    </>
  );
}

function AccountModal({ account, onClose }: { account: AccountRow; onClose: () => void }) {
  const tl = useT();
  const c = useCompany();
  const canWrite = c.has("customers.manage") || c.has("sales.create");
  const contacts = useApi<Contact[]>(`${c.base}/crm/contacts?customerId=${account.customerId}`);
  const activities = useApi<Activity[]>(`${c.base}/crm/activities?customerId=${account.customerId}`);
  const act = useAction();
  const blankContact = { id: null as string | null, name: "", designation: "", email: "", phone: "", isPrimary: false, isActive: true, notes: "" };
  const [contact, setContact] = useState<typeof blankContact | null>(null);
  const now = new Date(Date.now() - new Date().getTimezoneOffset() * 60000).toISOString().slice(0, 16);
  const blankActivity = { kind: "Call" as ActivityKind, contactId: "", activityAt: now, subject: "", notes: "", followUpOn: "" };
  const [activity, setActivity] = useState<typeof blankActivity | null>(null);

  const saveContact = () => contact && void act.run(async () => {
    await api(`${c.base}/crm/contacts${contact.id ? `/${contact.id}` : ""}`, { method: contact.id ? "PUT" : "POST", body: {
      customerId: account.customerId, name: contact.name, designation: contact.designation || null, email: contact.email || null, phone: contact.phone || null,
      isPrimary: contact.isPrimary, isActive: contact.isActive, notes: contact.notes || null } });
    setContact(null); contacts.reload();
  });
  const saveActivity = () => activity && void act.run(async () => {
    await api(`${c.base}/crm/activities`, { method: "POST", body: {
      customerId: account.customerId, contactId: activity.contactId || null, kind: activity.kind, activityAt: new Date(activity.activityAt).toISOString(),
      subject: activity.subject, notes: activity.notes || null, followUpOn: activity.followUpOn || null } });
    setActivity(null); activities.reload();
  });

  return (
    <Modal title={`${account.code} · ${account.name}`} open onClose={onClose} size="lg">
      <Alert>{act.error}</Alert>
      <div className="card-head"><h2>{tl("Contacts")}</h2>{canWrite && !contact && <Button onClick={() => setContact(blankContact)}>{tl("Add contact")}</Button>}</div>
      {contact && (
        <div className="form-grid">
          <Field label="Name" required><input aria-label={tl("Contact name")} value={contact.name} maxLength={150} onChange={(e) => setContact({ ...contact, name: e.target.value })} /></Field>
          <Field label="Designation"><input aria-label={tl("Designation")} value={contact.designation} maxLength={100} onChange={(e) => setContact({ ...contact, designation: e.target.value })} /></Field>
          <Field label="Email"><input aria-label={tl("Email")} type="email" value={contact.email} maxLength={200} onChange={(e) => setContact({ ...contact, email: e.target.value })} /></Field>
          <Field label="Phone"><input aria-label={tl("Phone")} value={contact.phone} maxLength={30} onChange={(e) => setContact({ ...contact, phone: e.target.value })} /></Field>
          <label className="check"><input type="checkbox" checked={contact.isPrimary} onChange={(e) => setContact({ ...contact, isPrimary: e.target.checked })} />{" "}{tl("Primary contact")}</label>
          <label className="check"><input type="checkbox" checked={contact.isActive} onChange={(e) => setContact({ ...contact, isActive: e.target.checked })} />{" "}{tl("Active")}</label>
          <div><Button variant="primary" busy={act.busy} disabled={!contact.name.trim()} onClick={saveContact}>{tl("Save contact")}</Button>
            <Button variant="ghost" onClick={() => setContact(null)}>{tl("Cancel")}</Button></div>
        </div>
      )}
      {contacts.loading && !contacts.data ? <Loading /> : !contacts.data?.length ? <p className="muted">{tl("No contacts yet.")}</p> : (
        <div className="table-wrap"><table data-testid="crm-contacts">
          <thead><tr><th>{tl("Name")}</th><th>{tl("Designation")}</th><th>{tl("Email")}</th><th>{tl("Phone")}</th><th /></tr></thead>
          <tbody>{contacts.data.map((x) => (
            <tr key={x.id}><td>{x.name}{x.isPrimary && <> <Badge tone="info">{tl("Primary")}</Badge></>}{!x.isActive && <> <Badge>{tl("Inactive")}</Badge></>}</td>
              <td>{x.designation ?? ""}</td><td>{x.email ?? ""}</td><td>{x.phone ?? ""}</td>
              <td>{canWrite && <Button variant="ghost" onClick={() => setContact({ id: x.id, name: x.name, designation: x.designation ?? "", email: x.email ?? "",
                phone: x.phone ?? "", isPrimary: x.isPrimary, isActive: x.isActive, notes: x.notes ?? "" })}>{tl("Edit")}</Button>}</td></tr>))}</tbody>
        </table></div>
      )}
      <div className="card-head"><h2>{tl("Activities")}</h2>{canWrite && !activity && <Button onClick={() => setActivity(blankActivity)}>{tl("Log activity")}</Button>}</div>
      {activity && (
        <div className="form-grid">
          <Field label="Type"><select aria-label={tl("Activity type")} value={activity.kind} onChange={(e) => setActivity({ ...activity, kind: e.target.value as ActivityKind })}>
            {ACTIVITY_KINDS.map((k) => <option key={k} value={k}>{tl(k)}</option>)}</select></Field>
          <Field label="Contact"><select aria-label={tl("Activity contact")} value={activity.contactId} onChange={(e) => setActivity({ ...activity, contactId: e.target.value })}>
            <option value="">{tl("None")}</option>{(contacts.data ?? []).filter((x) => x.isActive).map((x) => <option key={x.id} value={x.id}>{x.name}</option>)}</select></Field>
          <Field label="When"><input aria-label={tl("When")} type="datetime-local" value={activity.activityAt} onChange={(e) => setActivity({ ...activity, activityAt: e.target.value })} /></Field>
          <Field label="Follow up on" hint="Blank: no follow-up"><input aria-label={tl("Follow up on")} type="date" min={todayIso()} value={activity.followUpOn}
            onChange={(e) => setActivity({ ...activity, followUpOn: e.target.value })} /></Field>
          <Field label="Subject" required wide><input aria-label={tl("Subject")} value={activity.subject} maxLength={200} onChange={(e) => setActivity({ ...activity, subject: e.target.value })} /></Field>
          <Field label="Notes" wide><textarea aria-label={tl("Activity notes")} rows={2} value={activity.notes} maxLength={2000} onChange={(e) => setActivity({ ...activity, notes: e.target.value })} /></Field>
          <div><Button variant="primary" busy={act.busy} disabled={!activity.subject.trim()} onClick={saveActivity}>{tl("Save activity")}</Button>
            <Button variant="ghost" onClick={() => setActivity(null)}>{tl("Cancel")}</Button></div>
        </div>
      )}
      {activities.loading && !activities.data ? <Loading /> : !activities.data?.length ? <p className="muted">{tl("No activities logged.")}</p> :
        <ActivityTable rows={activities.data} onChanged={activities.reload} />}
    </Modal>
  );
}

function ActivityTable({ rows, showCustomer, onChanged }: { rows: Activity[]; showCustomer?: boolean; onChanged: () => void }) {
  const tl = useT();
  const c = useCompany();
  const canWrite = c.has("customers.manage") || c.has("sales.create");
  const act = useAction();
  const [closing, setClosing] = useState<Activity | null>(null);
  const [outcome, setOutcome] = useState("");
  const close = () => closing && void act.run(async () => {
    await api(`${c.base}/crm/activities/${closing.id}/follow-up-done`, { method: "POST", body: { outcome } });
    setClosing(null); setOutcome(""); onChanged();
  });
  return (
    <div className="card"><div className="table-wrap"><table data-testid="crm-activities">
      <thead><tr>{showCustomer && <th>{tl("Customer")}</th>}<th>{tl("When")}</th><th>{tl("Type")}</th><th>{tl("Subject")}</th><th>{tl("Contact")}</th><th>{tl("Follow-up")}</th><th /></tr></thead>
      <tbody>{rows.map((a) => (
        <tr key={a.id}>
          {showCustomer && <td>{a.customerName}</td>}
          <td>{dateTime(a.activityAt)}</td><td>{tl(a.kind)}</td><td>{a.subject}{a.notes && <div className="muted small">{a.notes}</div>}</td><td>{a.contactName ?? ""}</td>
          <td>{a.followUpOn ? (a.followUpDone ? <><Badge tone="good">{tl("Done")}</Badge> <span className="muted small">{a.followUpOutcome}</span></>
            : <>{date(a.followUpOn)}{a.overdue && <> <Badge tone="bad">{tl("Overdue")}</Badge></>}</>) : ""}</td>
          <td>{canWrite && a.followUpOn && !a.followUpDone && (closing?.id === a.id ? (
            <span className="inline-form"><input aria-label={tl("Outcome")} placeholder={tl("Outcome")} value={outcome} maxLength={1000} onChange={(e) => setOutcome(e.target.value)} />
              <Button variant="primary" busy={act.busy} disabled={!outcome.trim()} onClick={close}>{tl("Done")}</Button></span>
          ) : <Button variant="ghost" onClick={() => { setClosing(a); setOutcome(""); }}>{tl("Mark done")}</Button>)}</td>
        </tr>))}</tbody>
    </table></div><Alert>{act.error}</Alert></div>
  );
}
