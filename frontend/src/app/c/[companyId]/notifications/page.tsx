"use client";
import Link from "@/components/Link";
import { useRouter } from "next/navigation";
import { useState } from "react";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { dateTime } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { AppNotification, NotificationList, NotificationSettings } from "@/lib/types";
import { Alert, Badge, Button, Empty, Loading, PageHeader, Tabs } from "@/components/ui";
import { NOTIFICATIONS_CHANGED } from "@/components/NotificationBell";

const KIND: Record<AppNotification["kind"], { label: string; tone: "warn" | "info" | "bad" }> = {
  ApprovalRequest: { label: "Approval", tone: "warn" },
  Decision: { label: "Decision", tone: "info" },
  Exception: { label: "Exception", tone: "bad" },
};

export default function NotificationsPage() {
  const c = useCompany();
  const router = useRouter();
  const [tab, setTab] = useState<"unread" | "all">("unread");
  const [page, setPage] = useState(1);
  const { data, error, loading, reload } = useApi<NotificationList>(`${c.base}/notifications?unreadOnly=${tab === "unread"}&page=${page}&pageSize=50`);
  const act = useAction();

  const open = async (n: AppNotification) => {
    if (!n.readAt) {
      await api(`${c.base}/notifications/${n.id}/read`, { method: "POST" }).catch(() => undefined);
      window.dispatchEvent(new Event(NOTIFICATIONS_CHANGED));
    }
    if (n.link) router.push(`${c.path}/${n.link}`); else void reload();
  };
  const pages = data ? Math.max(1, Math.ceil(data.page.total / data.page.pageSize)) : 1;

  return (
    <div className="stack">
      <PageHeader title="Notifications" subtitle="Documents waiting for your approval, decisions on your documents, and exceptions such as low stock."
        actions={<Button disabled={!data?.unread} busy={act.busy}
          onClick={() => void act.run(async () => { await api(`${c.base}/notifications/read-all`, { method: "POST" }); window.dispatchEvent(new Event(NOTIFICATIONS_CHANGED)); await reload(); })}>Mark all as read</Button>} />
      <Tabs value={tab} onChange={(t) => { setTab(t); setPage(1); }}
        tabs={[{ id: "unread", label: `Unread${data ? ` (${data.unread})` : ""}` }, { id: "all", label: "All" }]} />
      <Alert>{error ?? act.error}</Alert>
      <div className="card">
        {loading && !data ? <Loading /> : !data || data.page.items.length === 0 ? (
          <Empty title={tab === "unread" ? "You're all caught up." : "No notifications yet."}>
            Requests appear here when a document needs your approval; you are told when someone decides on yours.
          </Empty>
        ) : (
          <ul className="note-list">
            {data.page.items.map((n) => (
              <li key={n.id} className={n.readAt || n.resolvedAt ? "" : "unread"}>
                <button className="note-item" onClick={() => void open(n)}>
                  <Badge tone={KIND[n.kind].tone}>{KIND[n.kind].label}</Badge>
                  <span className="note-text">
                    <span className="note-title">{n.title}</span>
                    {n.body && <span className="muted small">{n.body}</span>}
                    <span className="muted small">
                      {dateTime(n.createdAt)}
                      {n.resolvedAt && n.kind !== "Decision" && " · no longer waiting"}
                      {n.readAt && " · read"}
                    </span>
                  </span>
                </button>
              </li>
            ))}
          </ul>
        )}
        {pages > 1 && (
          <div className="pagination">
            <Button disabled={page <= 1} onClick={() => setPage(page - 1)}>Previous</Button>
            <span className="muted small">Page {page} of {pages}</span>
            <Button disabled={page >= pages} onClick={() => setPage(page + 1)}>Next</Button>
          </div>
        )}
      </div>
      <EmailSettings />
    </div>
  );
}

function EmailSettings() {
  const c = useCompany();
  const { data, error, setData } = useApi<NotificationSettings>(`${c.base}/notifications/settings`);
  const act = useAction();
  if (!data) return <Alert>{error}</Alert>;
  const toggle = (on: boolean) => void act.run(async () => setData(await api<NotificationSettings>(`${c.base}/notifications/settings`, { method: "PUT", body: { emailEnabled: on } })));
  return (
    <div className="card">
      <div className="card-head"><h2>E-mail</h2>
        {data.channel.configured ? <Badge tone="good">{data.channel.provider}</Badge> : <Badge tone="warn">Not configured</Badge>}</div>
      <div className="card-body stack">
        <Alert>{act.error}</Alert>
        {!data.channel.configured && (
          <Alert kind="info">No e-mail provider is set up on this server, so no e-mail is sent. Notifications still appear here and in the bell.
            An administrator enables e-mail by configuring an SMTP relay (Email__Smtp__* settings in the README).</Alert>
        )}
        <label className="check">
          <input type="checkbox" checked={data.emailEnabled} disabled={act.busy} onChange={(e) => toggle(e.target.checked)} />
          Also send my notifications by e-mail to <strong>{data.email}</strong> (applies to every company you belong to)
        </label>
        {data.outbox && (
          <p className="muted small">
            This company&apos;s e-mail: {data.outbox.pending} waiting, {data.outbox.sent} sent, {data.outbox.failed} failed after retries.
            {data.outbox.lastError && <> Last error: <code>{data.outbox.lastError}</code></>}
          </p>
        )}
        <p className="muted small">Approval requests go to users who hold the approval permission for the document&apos;s branch and amount. <Link href={`${c.path}/dashboard`}>Dashboard</Link> shows the full approval queues.</p>
      </div>
    </div>
  );
}
