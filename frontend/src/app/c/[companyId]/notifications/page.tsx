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
import { useT, rich } from "@/lib/i18n";

const KIND: Record<AppNotification["kind"], { label: string; tone: "warn" | "info" | "bad" }> = {
  ApprovalRequest: { label: "Approval", tone: "warn" },
  Decision: { label: "Decision", tone: "info" },
  Exception: { label: "Exception", tone: "bad" },
};

export default function NotificationsPage() {
  const tl = useT();
  const c = useCompany();
  const router = useRouter();
  const [tab, setTab] = useState<"unread" | "all">("unread");
  const [page, setPage] = useState(1);
  const { data, error, loading, reload } = useApi<NotificationList>(`${c.base}/notifications?unreadOnly=${tab === "unread"}&page=${page}&pageSize=50`, { written: true });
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
          onClick={() => void act.run(async () => { await api(`${c.base}/notifications/read-all`, { method: "POST" }); window.dispatchEvent(new Event(NOTIFICATIONS_CHANGED)); await reload(); })}>{tl("Mark all as read")}</Button>} />
      <Tabs value={tab} onChange={(t) => { setTab(t); setPage(1); }}
        tabs={[{ id: "unread", label: data ? tl("Unread ({count})", { count: data.unread }) : tl("Unread") }, { id: "all", label: "All" }]} />
      <Alert>{error ?? act.error}</Alert>
      <div className="card">
        {loading && !data ? <Loading /> : !data || data.page.items.length === 0 ? (
          <Empty title={tab === "unread" ? tl("You're all caught up.") : tl("No notifications yet.")}>
            {tl("Requests appear here when a document needs your approval; you are told when someone decides on yours.")}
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
                      {n.resolvedAt && n.kind !== "Decision" && tl(" · no longer waiting")}
                      {n.readAt && tl(" · read")}
                    </span>
                  </span>
                </button>
              </li>
            ))}
          </ul>
        )}
        {pages > 1 && (
          <div className="pagination">
            <Button disabled={page <= 1} onClick={() => setPage(page - 1)}>{tl("Previous")}</Button>
            <span className="muted small">{tl("Page {page} of {pages}", { page, pages })}</span>
            <Button disabled={page >= pages} onClick={() => setPage(page + 1)}>{tl("Next")}</Button>
          </div>
        )}
      </div>
      <EmailSettings />
    </div>
  );
}

function EmailSettings() {
  const tl = useT();
  const c = useCompany();
  const { data, error, setData } = useApi<NotificationSettings>(`${c.base}/notifications/settings`);
  const act = useAction();
  if (!data) return <Alert>{error}</Alert>;
  const toggle = (on: boolean) => void act.run(async () => setData(await api<NotificationSettings>(`${c.base}/notifications/settings`, { method: "PUT", body: { emailEnabled: on } })));
  return (
    <div className="card">
      <div className="card-head"><h2>{tl("E-mail")}</h2>
        {data.channel.configured ? <Badge tone="good">{data.channel.provider}</Badge> : <Badge tone="warn">{tl("Not configured")}</Badge>}</div>
      <div className="card-body stack">
        <Alert>{act.error}</Alert>
        {!data.channel.configured && (
          <Alert kind="info">{tl("No e-mail provider is set up on this server, so no e-mail is sent. Notifications still appear here and in the bell. An administrator enables e-mail by configuring an SMTP relay (Email__Smtp__* settings in the README).")}</Alert>
        )}
        <label className="check">
          <input type="checkbox" checked={data.emailEnabled} disabled={act.busy} onChange={(e) => toggle(e.target.checked)} />
          <span>{rich(tl("Also send my notifications by e-mail to {email} (applies to every company you belong to)"), { email: <strong>{data.email}</strong> })}</span>
        </label>
        {data.outbox && (
          <p className="muted small">
            {tl("This company's e-mail: {pending} waiting, {sent} sent, {failed} failed after retries.", { pending: data.outbox.pending, sent: data.outbox.sent, failed: data.outbox.failed })}
            {data.outbox.lastError && <>{" "}{tl("Last error:")}{" "}<code>{data.outbox.lastError}</code></>}
          </p>
        )}
        <p className="muted small">{rich(tl("Approval requests go to users who hold the approval permission for the document's branch and amount. {link} shows the full approval queues."), { link: <Link href={`${c.path}/dashboard`}>{tl("Dashboard")}</Link> })}</p>
      </div>
    </div>
  );
}
